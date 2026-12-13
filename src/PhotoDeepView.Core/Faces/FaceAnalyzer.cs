using FaceAiSharp;
using PhotoDeepView.Core.Imaging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PhotoDeepView.Core.Faces;

/// <summary>
/// Un visage trouvé sur une photo : cadre en fraction de l'image (0–1), confiance du détecteur,
/// signature (embedding ArcFace de 512 valeurs, normalisée) et petite vignette JPEG du visage.
/// </summary>
public sealed record DetectedFace(float X, float Y, float Width, float Height, float Confidence, float[] Embedding, byte[] Crop);

/// <summary>
/// Détection et signature des visages, entièrement en local (modèles ONNX SCRFD et ArcFace livrés avec l'application,
/// exécutés par ONNX Runtime) : aucune image n'est envoyée à un serveur, pas même au modèle d'IA de l'utilisateur.
/// </summary>
public sealed class FaceAnalyzer
{
    /// <summary>Côté long de l'image analysée : assez grand pour les visages d'une photo de groupe.</summary>
    public const int ImageSide = 1280;

    /// <summary>Visages plus petits (en pixels sur l'image analysée) ignorés : trop flous pour être reconnus.</summary>
    public const int MinFaceSide = 36;

    public const float MinConfidence = 0.6f;

    private const int CropSide = 128;

    private static readonly Lazy<FaceAnalyzer?> SharedInstance = new(TryCreate, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly IFaceDetectorWithLandmarks _detector;
    private readonly IFaceEmbeddingsGenerator _embedder;
    private readonly MagickImagePreparer _preparer = new(ImageSide, 92);
    private readonly Lock _lock = new();

    private FaceAnalyzer(IFaceDetectorWithLandmarks detector, IFaceEmbeddingsGenerator embedder)
    {
        _detector = detector;
        _embedder = embedder;
    }

    /// <summary>
    /// Instance partagée (les modèles pèsent une cinquantaine de Mo en mémoire). Null si les modèles
    /// ou ONNX Runtime manquent sur cette machine : la reconnaissance des visages est alors simplement indisponible.
    /// </summary>
    public static FaceAnalyzer? Shared => SharedInstance.Value;

    /// <summary>Raison de l'indisponibilité, pour l'afficher à l'utilisateur.</summary>
    public static string? UnavailableReason { get; private set; }

    private static FaceAnalyzer? TryCreate()
    {
        try
        {
            // Tout reste local : la télémétrie d'ONNX Runtime est coupée avant sa création (variable native),
            // puis désactivée aussi par l'API (événements Windows).
            OnnxTelemetry.Disable();
            Microsoft.ML.OnnxRuntime.OrtEnv.Instance().DisableTelemetryEvents();
            return new FaceAnalyzer(FaceAiSharpBundleFactory.CreateFaceDetectorWithLandmarks(),
                FaceAiSharpBundleFactory.CreateFaceEmbeddingsGenerator());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            UnavailableReason = ex.Message;
            return null;
        }
    }

    public bool CanAnalyze(string path) => _preparer.CanPrepare(path);

    public async Task<IReadOnlyList<DetectedFace>> AnalyzeAsync(string path, CancellationToken cancellationToken = default)
    {
        var prepared = await _preparer.PrepareAsync(path, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return await Task.Run(() => AnalyzeImage(prepared.Bytes), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Analyse une image déjà décodable (JPEG, PNG…).</summary>
    public IReadOnlyList<DetectedFace> AnalyzeImage(byte[] imageBytes)
    {
        using var image = Image.Load<Rgb24>(imageBytes);
        lock (_lock)
        {
            var faces = new List<DetectedFace>();
            foreach (var face in _detector.DetectFaces(image))
            {
                var box = face.Box;
                if ((face.Confidence ?? 0) < MinConfidence || Math.Min(box.Width, box.Height) < MinFaceSide || face.Landmarks is null)
                {
                    continue;
                }
                using var aligned = image.Clone();
                _embedder.AlignFaceUsingLandmarks(aligned, face.Landmarks);
                var embedding = _embedder.GenerateEmbedding(aligned);
                Normalize(embedding);
                faces.Add(new DetectedFace(
                    Clamp01(box.X / image.Width), Clamp01(box.Y / image.Height),
                    Clamp01(box.Width / image.Width), Clamp01(box.Height / image.Height),
                    face.Confidence ?? 0, embedding, Crop(image, box)));
            }
            return faces;
        }
    }

    /// <summary>Vignette carrée du visage, avec un peu de marge autour.</summary>
    private static byte[] Crop(Image<Rgb24> image, RectangleF box)
    {
        var side = Math.Max(box.Width, box.Height) * 1.4f;
        var cx = box.X + box.Width / 2;
        var cy = box.Y + box.Height / 2;
        var x = (int)Math.Clamp(cx - side / 2, 0, image.Width - 1);
        var y = (int)Math.Clamp(cy - side / 2, 0, image.Height - 1);
        var w = (int)Math.Clamp(side, 1, image.Width - x);
        var h = (int)Math.Clamp(side, 1, image.Height - y);
        using var crop = image.Clone(c => c.Crop(new Rectangle(x, y, w, h)).Resize(new ResizeOptions
        {
            Size = new Size(CropSide, CropSide),
            Mode = ResizeMode.Crop,
        }));
        using var stream = new MemoryStream();
        crop.SaveAsJpeg(stream, new JpegEncoder { Quality = 85 });
        return stream.ToArray();
    }

    private static float Clamp01(float value) => Math.Clamp(value, 0f, 1f);

    internal static void Normalize(float[] vector)
    {
        var norm = MathF.Sqrt(System.Numerics.Tensors.TensorPrimitives.Dot<float>(vector, vector));
        if (norm <= 0) return;
        for (var i = 0; i < vector.Length; i++) vector[i] /= norm;
    }
}
