using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Embedded;

/// <summary>Modèles proposés par PhotoDeepView, du plus léger au plus gros.</summary>
public static class EmbeddedModelCatalog
{
    public const string LightId = "qwen3-vl-2b", MediumId = "qwen3-vl-4b", LargeId = "qwen3-vl-8b", SearchId = "bge-m3";

    /// <summary>
    /// Fichiers publiés par les auteurs de Qwen3-VL ; bge-m3 converti par GPUStack. La version est figée (identifiant du dépôt)
    /// et l'empreinte contrôlée : le fichier ne peut pas changer à notre insu.
    /// </summary>
    public static IReadOnlyList<EmbeddedModel> All { get; } =
    [
        Vision(LightId, "Qwen3-VL 2B", "2B", "52d6c8ffea26cc873ac5ad116f8631268d7eb503", layers: 28, workingMb: 1300,
            1_107_409_952, "089d75c52f4b7ffc56ba998ffc50aae89fcafc755f9e7208aacca281dca6c2ae",
            445_053_216, "f9a68fabba69c3b81e153367b2c7521030b0fa8bb0de400c9599c8e6725f9c82"),
        Vision(MediumId, "Qwen3-VL 4B", "4B", "1cd86afb9a95c410a6038ab3b40d8b578c892266", layers: 36, workingMb: 1700,
            2_497_281_664, "66358cb18bb6b3b1b6675aa412c7a88ef01d228f481184d13668e5201c730a0a",
            453_974_304, "30ba2c7dd3127a4561b6cba9d13d0f711c91bdb38742e2f56d73c8cb596bd06d"),
        Vision(LargeId, "Qwen3-VL 8B", "8B", "f982a07559d4a2f6c8744d840bf6fccab30eea96", layers: 36, workingMb: 1900,
            5_027_784_800, "67d1659bfe71b89d50b45a4ad1a9e5b997e5bb16ce5da66a6a6167abd569e9e2",
            752_289_728, "c6ba85508d82f42590e6eb77d5340369ab6fecf107a7561d809523d8aa5f3bfd"),
        new(SearchId, "bge-m3", EmbeddedModelKind.Embedding,
            new("bge-m3-Q8_0.gguf",
                new Uri("https://huggingface.co/gpustack/bge-m3-GGUF/resolve/2d48f1737679ad900d5c26c5aad5410e9c70fdca/bge-m3-Q8_0.gguf"),
                634_553_760, "950f4a8e5e19477a6d3c26d2f162233c20002c601f75e4b002e3239997821167"),
            Projector: null, Layers: 24, WorkingMemory: 300L << 20, "MIT", new Uri("https://huggingface.co/gpustack/bge-m3-GGUF")),
    ];

    private static EmbeddedModel Vision(string id, string name, string size, string revision, int layers, long workingMb,
        long weightsSize, string weightsHash, long projectorSize, string projectorHash)
    {
        var page = $"https://huggingface.co/Qwen/Qwen3-VL-{size}-Instruct-GGUF";
        EmbeddedModelFile File(string file, long length, string hash) => new(file, new Uri($"{page}/resolve/{revision}/{file}"), length, hash);
        return new EmbeddedModel(id, name, EmbeddedModelKind.Vision,
            File($"Qwen3VL-{size}-Instruct-Q4_K_M.gguf", weightsSize, weightsHash),
            File($"mmproj-Qwen3VL-{size}-Instruct-Q8_0.gguf", projectorSize, projectorHash),
            layers, workingMb << 20, "Apache 2.0", new Uri(page));
    }

    public static EmbeddedModel? Find(string? id) => All.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.Ordinal));

    /// <summary>Le modèle demandé, ou une erreur claire (réglage venu d'une autre version, modèle retiré…).</summary>
    public static EmbeddedModel Require(string? id, EmbeddedModelKind kind) =>
        Find(id) is { } model && model.Kind == kind
            ? model
            : throw new EmbeddedEngineException(L.F("Modèle intégré inconnu : « {0} ». Choisissez-en un dans Paramètres › Modèle d'IA.", id));
}
