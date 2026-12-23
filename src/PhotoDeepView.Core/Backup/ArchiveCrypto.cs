using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Backup;

/// <summary>Mot de passe refusé (faux, ou fichier altéré : AES-GCM ne fait pas la différence).</summary>
public sealed class WrongPasswordException() : CryptographicException(L.T("Mot de passe incorrect, ou archive abîmée."));

/// <summary>
/// 2.9 : chiffrement d'une archive par mot de passe. AES-256-GCM, clé tirée du mot de passe par PBKDF2-HMAC-SHA256
/// (600 000 itérations, sel aléatoire de 16 octets). Le fichier est chiffré par blocs de 1 Mio, chacun authentifié
/// avec son numéro et un indicateur « dernier bloc » : un bloc modifié, échangé, retiré ou ajouté est refusé.
/// </summary>
/// <remarks>
/// Format : « PDVENC01 » (8 octets), itérations (4 octets, gros-boutien), sel (16), préfixe de nonce (4), puis les
/// blocs : longueur chiffrée (4) et texte chiffré suivi de son étiquette de 16 octets. Nonce = préfixe ‖ numéro (8).
/// Données associées : en-tête complet ‖ numéro (8) ‖ dernier (1).
/// </remarks>
public static class ArchiveCrypto
{
    public const int Iterations = 600_000;
    public const int ChunkSize = 1 << 20;
    public const int MinPasswordLength = 8;
    private static readonly byte[] Magic = "PDVENC01"u8.ToArray();
    private const int SaltSize = 16;
    private const int TagSize = 16;
    private const int HeaderSize = 8 + 4 + SaltSize + 4;

    /// <summary>Plafond d'itérations accepté à la lecture : un fichier piégé ne doit pas bloquer l'application.</summary>
    private const int MaxIterations = 10_000_000;

    /// <summary>Vrai si le fichier commence par la signature d'une archive chiffrée.</summary>
    public static bool IsEncrypted(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> head = stackalloc byte[8];
            return stream.ReadAtLeast(head, 8, throwOnEndOfStream: false) == 8 && head.SequenceEqual(Magic);
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>Message d'erreur si le mot de passe est trop faible, sinon null.</summary>
    public static string? CheckPassword(string password) =>
        password.Length < MinPasswordLength ? L.F("Le mot de passe doit compter au moins {0} caractères.", MinPasswordLength) : null;

    public static void Encrypt(string sourcePath, string destinationPath, string password, int iterations = Iterations)
    {
        if (CheckPassword(password) is { } problem) throw new ArgumentException(problem, nameof(password));
        var header = new byte[HeaderSize];
        Magic.CopyTo(header, 0);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(8), iterations);
        RandomNumberGenerator.Fill(header.AsSpan(12, SaltSize + 4));
        var key = DeriveKey(password, header.AsSpan(12, SaltSize).ToArray(), iterations);
        try
        {
            using var aes = new AesGcm(key, TagSize);
            using var input = File.OpenRead(sourcePath);
            using var output = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write);
            output.Write(header);
            var plain = new byte[ChunkSize];
            var next = new byte[ChunkSize];
            var read = input.ReadAtLeast(plain, ChunkSize, throwOnEndOfStream: false);
            var length = new byte[4];
            long index = 0;
            while (true)
            {
                var nextRead = read == ChunkSize ? input.ReadAtLeast(next, ChunkSize, throwOnEndOfStream: false) : 0;
                var last = nextRead == 0;
                var cipher = new byte[read + TagSize];
                aes.Encrypt(Nonce(header, index), plain.AsSpan(0, read), cipher.AsSpan(0, read), cipher.AsSpan(read), Aad(header, index, last));
                BinaryPrimitives.WriteInt32BigEndian(length, cipher.Length);
                output.Write(length);
                output.Write(cipher);
                if (last) break;
                (plain, next) = (next, plain);
                read = nextRead;
                index++;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Déchiffre vers <paramref name="destinationPath"/> ; lève <see cref="WrongPasswordException"/> si le mot de passe est faux.</summary>
    public static void Decrypt(string sourcePath, string destinationPath, string password)
    {
        using var input = File.OpenRead(sourcePath);
        var header = new byte[HeaderSize];
        if (input.ReadAtLeast(header, HeaderSize, throwOnEndOfStream: false) != HeaderSize || !header.AsSpan(0, 8).SequenceEqual(Magic))
        {
            throw new InvalidDataException(L.T("Ce fichier n'est pas une archive chiffrée de PhotoDeepView."));
        }
        var iterations = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(8));
        if (iterations is < 100_000 or > MaxIterations) throw new InvalidDataException(L.T("Ce fichier n'est pas une archive chiffrée de PhotoDeepView."));
        var key = DeriveKey(password, header.AsSpan(12, SaltSize).ToArray(), iterations);
        var completed = false;
        try
        {
            using var aes = new AesGcm(key, TagSize);
            using var output = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write);
            Span<byte> length = stackalloc byte[4];
            long index = 0;
            while (true)
            {
                if (input.ReadAtLeast(length, 4, throwOnEndOfStream: false) != 4) throw new WrongPasswordException(); // tronqué
                var size = BinaryPrimitives.ReadInt32BigEndian(length);
                if (size < TagSize || size > ChunkSize + TagSize) throw new WrongPasswordException();
                var cipher = new byte[size];
                if (input.ReadAtLeast(cipher, size, throwOnEndOfStream: false) != size) throw new WrongPasswordException();
                var last = input.Position == input.Length;
                var plain = new byte[size - TagSize];
                try
                {
                    aes.Decrypt(Nonce(header, index), cipher.AsSpan(0, plain.Length), cipher.AsSpan(plain.Length), plain, Aad(header, index, last));
                }
                catch (AuthenticationTagMismatchException)
                {
                    throw new WrongPasswordException();
                }
                output.Write(plain);
                if (last) break;
                index++;
            }
            completed = true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            if (!completed)
            {
                try
                {
                    File.Delete(destinationPath);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    private static byte[] DeriveKey(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC)), salt, iterations, HashAlgorithmName.SHA256, 32);

    private static byte[] Nonce(byte[] header, long index)
    {
        var nonce = new byte[12];
        header.AsSpan(8 + 4 + SaltSize, 4).CopyTo(nonce);
        BinaryPrimitives.WriteInt64BigEndian(nonce.AsSpan(4), index);
        return nonce;
    }

    private static byte[] Aad(byte[] header, long index, bool last)
    {
        var aad = new byte[HeaderSize + 9];
        header.CopyTo(aad, 0);
        BinaryPrimitives.WriteInt64BigEndian(aad.AsSpan(HeaderSize), index);
        aad[^1] = last ? (byte)1 : (byte)0;
        return aad;
    }
}
