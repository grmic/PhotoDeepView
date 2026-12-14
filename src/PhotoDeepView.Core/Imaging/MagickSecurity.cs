using ImageMagick;
using ImageMagick.Configuration;

namespace PhotoDeepView.Core.Imaging;

/// <summary>
/// Règles de sécurité d'ImageMagick, appliquées une seule fois, avant toute autre utilisation de Magick.NET
/// (ImageMagick ne les lit qu'à son démarrage) :
/// <list type="bullet">
/// <item>seuls les formats de photo sont autorisés (JPEG, PNG, WebP, TIFF, HEIC, RAW). Un fichier « .jpg » qui contiendrait
/// en réalité un dessin SVG, du PostScript, un script MSL… est refusé : ces formats peuvent lire d'autres fichiers
/// de l'ordinateur ou des adresses Internet ;</item>
/// <item>aucun programme externe (Ghostscript…) n'est lancé ;</item>
/// <item>taille d'image plafonnée, pour qu'un fichier piégé (« bombe ») ne sature ni la mémoire ni le disque.</item>
/// </list>
/// </summary>
public static class MagickSecurity
{
    /// <summary>Côté maximal accepté, en pixels (les plus grands panoramas et scans restent loin en dessous).</summary>
    public const ulong MaxSide = 60_000;

    /// <summary>Nombre maximal d'images dans un même fichier (pages d'un TIFF…).</summary>
    public const ulong MaxFrames = 64;

    /// <summary>Formats autorisés : ceux que PhotoDeepView lit ou écrit, rien d'autre.</summary>
    internal const string AllowedCoders =
        "{JPEG,JPG,JPE,PNG,WEBP,TIFF,TIF,HEIC,HEIF,DNG,CR2,CR3,NEF,ARW,RAF,ORF,RW2,PEF,SRW,RGB,GRAY,XC}";

    internal const string Policy = $"""
        <policymap>
          <policy domain="delegate" rights="none" pattern="*" />
          <policy domain="coder" rights="none" pattern="*" />
          <policy domain="coder" rights="read | write" pattern="{AllowedCoders}" />
          <policy domain="path" rights="none" pattern="@*" />
        </policymap>
        """;

    private static readonly Lock Gate = new();
    private static bool _applied;

    /// <summary>Applique les règles (sans effet après le premier appel).</summary>
    public static void Apply()
    {
        lock (Gate)
        {
            if (_applied) return;
            var configuration = ConfigurationFiles.Default;
            configuration.Policy.Data = Policy;
            MagickNET.Initialize(configuration);
            ResourceLimits.Width = MaxSide;
            ResourceLimits.Height = MaxSide;
            ResourceLimits.ListLength = MaxFrames;
            _applied = true;
        }
    }
}
