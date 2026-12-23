using System.Diagnostics;
using System.Text;
using LLama;
using LLama.Common;
using LLama.Exceptions;
using LLama.Native;
using LLama.Sampling;
using PhotoDeepView.Core.Diagnostics;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Settings;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Embedded;

/// <summary>Durées de la dernière réponse du modèle vision, pour le test de la fenêtre des modèles.</summary>
/// <param name="Load">Chargement du modèle (zéro s'il était déjà en mémoire).</param>
/// <param name="Answer">Lecture de l'image et de la consigne, puis écriture de la réponse.</param>
/// <param name="GpuLayers">Couches confiées à la carte graphique ; 0 = processeur seul.</param>
public sealed record EmbeddedRun(TimeSpan Load, TimeSpan Answer, int Tokens, int GpuLayers);

/// <summary>
/// Moteur du modèle intégré (2.12) : fait tourner llama.cpp dans PhotoDeepView, par LLamaSharp. Le modèle est chargé à la première
/// demande, gardé en mémoire tant qu'il sert, puis déchargé après <see cref="IdleDelay"/>. Une seule demande à la fois.
/// Le moteur vit dans l'application : s'il plante, elle se ferme. La mémoire libre est donc contrôlée avant de charger, et un
/// chargement qui a fermé l'application n'est pas recommencé tout seul (<see cref="CrashGuard"/>).
/// </summary>
public sealed class EmbeddedEngine : IEmbeddedEngine, IDisposable
{
    public static readonly TimeSpan IdleDelay = TimeSpan.FromMinutes(10);

    /// <summary>Taille du contexte (en jetons) : image, consigne et réponse. Agrandi à la demande, jusqu'au maximum.</summary>
    internal const uint DefaultContext = 8192;
    internal const uint MaxContext = 16384;

    /// <summary>Longueur maximale d'une réponse quand la demande n'en fixe pas.</summary>
    internal const int DefaultMaxTokens = 2048;

    /// <summary>Jetons au plus pour une image : au-delà, elle est réduite par le moteur. Le processeur seul est bien plus lent.</summary>
    internal const int MaxImageTokensGpu = 2048;
    internal const int MaxImageTokensCpu = 1024;

    private const int EmbeddingContext = 2048;

    private readonly EmbeddedModelManager _models;
    private readonly CrashGuard _guard;
    private readonly Func<(long Total, long Available)> _memory;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Timer _idle;
    private VisionModel? _vision;
    private EmbeddingModel? _embedding;
    private volatile bool _disposed;

    public EmbeddedEngine(EmbeddedModelManager models, CrashGuard guard, Func<(long Total, long Available)>? memory = null)
    {
        _models = models;
        _guard = guard;
        _memory = memory ?? SystemMemory.Read;
        _idle = new Timer(_ => UnloadIfIdle());
    }

    public static EmbeddedEngine Shared { get; } = new(EmbeddedModelManager.Shared,
        new CrashGuard(Path.Combine(SettingsStore.DefaultDataFolder, "modele-en-chargement.txt")));

    /// <summary>Moteur utilisé par l'application ; un faux moteur dans les tests.</summary>
    public static IEmbeddedEngine Current { get; internal set; } = Shared;

    /// <summary>Dernière réponse du modèle vision.</summary>
    public EmbeddedRun? LastRun { get; private set; }

    /// <summary>Permet un nouvel essai après un chargement qui a fermé l'application (l'utilisateur le demande lui-même).</summary>
    public void AllowRetry() => _guard.Clear();

    public Task<string> ChatAsync(EmbeddedModel model, PreparedImage? image, IReadOnlyList<ChatTurn> turns, ChatOptions? options,
        CancellationToken cancellationToken) =>
        RunAsync(token =>
        {
            var clock = Stopwatch.StartNew();
            var loaded = _vision is null || _vision.Id != model.Id;
            var vision = GetVision(model);
            var load = loaded ? clock.Elapsed : TimeSpan.Zero;
            clock.Restart();
            var (text, tokens) = vision.Answer(image, turns, options ?? new ChatOptions(), token);
            LastRun = new EmbeddedRun(load, clock.Elapsed, tokens, vision.GpuLayers);
            return text;
        }, cancellationToken);

    public Task<float[][]> EmbedAsync(EmbeddedModel model, IReadOnlyList<string> texts, CancellationToken cancellationToken) =>
        RunAsync(token =>
        {
            var embedding = GetEmbedding(model);
            return texts.Select(t => embedding.Embed(t, token)).ToArray();
        }, cancellationToken);

    /// <summary>Une demande à la fois, hors du fil de l'interface ; l'arrêt de l'application l'interrompt.</summary>
    private async Task<T> RunAsync<T>(Func<CancellationToken, T> work, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        await _gate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            _idle.Change(Timeout.Infinite, Timeout.Infinite);
            var result = await Task.Run(() => work(linked.Token), linked.Token).ConfigureAwait(false);
            _guard.Leave(); // chargement et première réponse passés sans planter
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not EmbeddedEngineException)
        {
            _guard.Leave();
            // État du contexte inconnu après une erreur : le modèle sera rechargé à la prochaine demande.
            Unload();
            if (IsEngineFailure(ex))
            {
                throw new EmbeddedEngineException(L.F("Le modèle intégré s'est arrêté : {0}", ex.Message), ex);
            }
            throw;
        }
        catch
        {
            _guard.Leave();
            throw;
        }
        finally
        {
            if (!_disposed) _idle.Change(IdleDelay, Timeout.InfiniteTimeSpan);
            _gate.Release();
        }
    }

    private static bool IsEngineFailure(Exception ex) =>
        ex is RuntimeError or LoadWeightsFailedException or LLamaDecodeError or DllNotFoundException or TypeInitializationException
            or EntryPointNotFoundException or BadImageFormatException;

    private VisionModel GetVision(EmbeddedModel model)
    {
        if (_vision?.Id == model.Id) return _vision;
        _vision?.Dispose();
        _vision = null;
        _vision = Load(model, layers => new VisionModel(model, _models.PathOf(model, model.Weights), _models.PathOf(model, model.Projector!), layers));
        return _vision;
    }

    private EmbeddingModel GetEmbedding(EmbeddedModel model)
    {
        if (_embedding?.Id == model.Id) return _embedding;
        _embedding?.Dispose();
        _embedding = null;
        _embedding = Load(model, layers => new EmbeddingModel(model.Id, _models.PathOf(model, model.Weights), layers));
        return _embedding;
    }

    private T Load<T>(EmbeddedModel model, Func<int, T> load)
    {
        if (!_models.IsInstalled(model))
        {
            throw new EmbeddedEngineException(L.F("Le modèle {0} n'est pas installé. Téléchargez-le dans Fichier › Modèles d'IA intégrés.", model.Name));
        }
        if (_guard.CrashedLoading(model.Id))
        {
            throw new EmbeddedEngineException(L.F("La dernière fois, PhotoDeepView s'est fermé pendant le chargement de {0}. Choisissez un modèle plus léger, ou réessayez avec « Tester » dans Fichier › Modèles d'IA intégrés.", model.Name));
        }
        _guard.Enter(model.Id);
        try
        {
            NativeRuntime.EnsureReady();
            var (_, available) = _memory();
            var gpu = NativeRuntime.FindGpu();
            var layers = GpuLayers(model, gpu);
            CheckMemory(model, gpu, layers, available);
            try
            {
                return load(layers);
            }
            catch (Exception ex) when (layers > 0 && IsEngineFailure(ex))
            {
                // La carte graphique a refusé (pilote, mémoire prise par une autre application) : processeur seul, plus lent.
                ErrorLog.Shared?.Write("ATTENTION", L.T("Modèle intégré"), model.Name, L.T("Chargement impossible sur la carte graphique : essai avec le processeur seul."), ex);
                CheckMemory(model, null, 0, _memory().Available);
                return load(0);
            }
        }
        catch (Exception ex) when (IsEngineFailure(ex))
        {
            throw new EmbeddedEngineException(L.F("Impossible de charger le modèle {0} : {1}", model.Name, NativeRuntime.LastError ?? ex.Message), ex);
        }
    }

    /// <summary>Toutes les couches sur la carte graphique si elles y tiennent, une partie sinon, aucune si cela n'apporterait rien.</summary>
    internal static int GpuLayers(EmbeddedModel model, GpuInfo? gpu)
    {
        if (gpu is null) return 0;
        const int all = 999;
        if (gpu.SharedMemory || gpu.FreeMemory >= model.MemoryNeeded) return all;
        var forLayers = gpu.FreeMemory - model.WorkingMemory - (model.Projector?.Size ?? 0);
        var layers = (int)(forLayers / (double)model.Weights.Size * model.Layers);
        return layers < model.Layers / 4 ? 0 : Math.Min(layers, model.Layers);
    }

    /// <summary>Refuse de charger quand la mémoire libre ne suffit pas : le système fermerait l'application.</summary>
    internal static void CheckMemory(EmbeddedModel model, GpuInfo? gpu, int layers, long available)
    {
        if (available <= 0) return; // inconnue
        // Carte graphique avec sa propre mémoire : seul ce qui n'y est pas compte, plus une petite part de travail.
        var onGpu = gpu is { SharedMemory: false } && layers > 0 ? Math.Min(1.0, layers / (double)model.Layers) : 0;
        var needed = (long)(model.MemoryNeeded * (1 - onGpu)) + (onGpu > 0 ? 512L << 20 : 0);
        if (needed <= available) return;
        throw new EmbeddedEngineException(L.F("Pas assez de mémoire libre pour {0} : il faut {1} Go, il en reste {2}. Fermez d'autres applications (LM Studio, par exemple) ou choisissez un modèle plus léger.",
            model.Name, ModelDownloader.Gigabytes(needed), ModelDownloader.Gigabytes(available)));
    }

    /// <summary>Libère la mémoire tout de suite (modèle effacé ou remplacé). Attend la fin de la demande en cours.</summary>
    public async Task UnloadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Unload();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void UnloadIfIdle()
    {
        if (!_gate.Wait(0)) return; // il travaille de nouveau
        try
        {
            Unload();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void Unload()
    {
        _vision?.Dispose();
        _vision = null;
        _embedding?.Dispose();
        _embedding = null;
    }

    /// <summary>
    /// À la fermeture de l'application : interrompt la réponse en cours et rend la mémoire. Sans cela, le pilote graphique de
    /// macOS peut signaler un plantage à la sortie.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _shutdown.Cancel();
        _idle.Dispose();
        if (_gate.Wait(TimeSpan.FromSeconds(15)))
        {
            Unload();
            _gate.Release();
        }
        _guard.Leave();
    }

    /// <summary>Le modèle vision en mémoire.</summary>
    private sealed class VisionModel : IDisposable
    {
        private readonly LLamaWeights _weights;
        private readonly MtmdWeights _projector;
        private readonly ModelParams _parameters;
        private readonly string _marker;
        private LLamaContext _context;

        public VisionModel(EmbeddedModel model, string weights, string projector, int gpuLayers)
        {
            Id = model.Id;
            GpuLayers = gpuLayers;
            _parameters = new ModelParams(weights)
            {
                ContextSize = DefaultContext,
                GpuLayerCount = gpuLayers,
                BatchSize = 2048,
                UBatchSize = 512,
            };
            _weights = LLamaWeights.LoadFromFile(_parameters);
            try
            {
                var options = MtmdContextParams.Default();
                options.UseGpu = gpuLayers > 0;
                options.PrintTimings = false;
                options.Warmup = false;
                options.NThreads = Math.Max(1, Environment.ProcessorCount / 2);
                options.ImageMaxTokens = gpuLayers > 0 ? MaxImageTokensGpu : MaxImageTokensCpu;
                _projector = MtmdWeights.LoadFromFile(projector, _weights, options);
                _marker = options.MediaMarker ?? NativeApi.MtmdDefaultMarker() ?? "<__media__>";
                _context = _weights.CreateContext(_parameters);
            }
            catch
            {
                _projector?.Dispose();
                _weights.Dispose();
                throw;
            }
        }

        public string Id { get; }
        public int GpuLayers { get; }

        public (string Text, int Tokens) Answer(PreparedImage? image, IReadOnlyList<ChatTurn> turns, ChatOptions options, CancellationToken token)
        {
            var maxTokens = options.MaxTokens ?? DefaultMaxTokens;
            using var embed = image is null ? null
                : SafeMtmdEmbed.FromMediaBuffer(_projector.NativeHandle, image.Bytes)
                  ?? throw new InvalidDataException(L.T("Image illisible par le modèle intégré."));
            using var chunks = Tokenize(embed, turns, maxTokens, token);
            token.ThrowIfCancellationRequested();

            _context.NativeHandle.MemoryClear();
            var past = 0;
            for (ulong i = 0; i < chunks.Size; i++)
            {
                var status = _projector.NativeHandle.EvaluateChunk(chunks.GetChunkPtr(i), _context.NativeHandle, ref past, 0,
                    (int)_context.BatchSize, logitsLast: i == chunks.Size - 1);
                if (status != 0) throw new RuntimeError($"mtmd_helper_eval_chunk_single : {status}");
                token.ThrowIfCancellationRequested();
            }

            using var sampler = CreateSampler(options);
            var decoder = new StreamingTokenDecoder(_context);
            var text = new StringBuilder();
            var batch = new LLamaBatch();
            var count = 0;
            while (count < maxTokens)
            {
                token.ThrowIfCancellationRequested();
                var next = sampler.Sample(_context.NativeHandle, -1);
                if (next.IsEndOfGeneration(_weights.Vocab)) break;
                decoder.Add(next);
                text.Append(decoder.Read());
                count++;
                batch.Clear();
                batch.Add(next, past++, LLamaSeqId.Zero, logits: true);
                var result = _context.NativeHandle.Decode(batch);
                if (result != DecodeResult.Ok) throw new LLamaDecodeError(result);
            }
            return (text.ToString(), count);
        }

        /// <summary>
        /// Découpe la conversation. Trop longue pour le contexte, celui-ci est agrandi ; au maximum, les échanges les plus anciens
        /// du chat sont laissés de côté (le premier message, qui porte l'image, et le dernier sont toujours gardés).
        /// </summary>
        private SafeMtmdInputChunks Tokenize(SafeMtmdEmbed? embed, IReadOnlyList<ChatTurn> turns, int maxTokens, CancellationToken token)
        {
            var kept = turns.ToList();
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var prompt = BuildPrompt(kept, embed is not null);
                var status = embed is null
                    ? _projector.Tokenize(prompt, true, true, [], out var chunks)
                    : _projector.Tokenize(prompt, true, true, [embed], out chunks);
                if (status != 0 || chunks is null) throw new RuntimeError($"mtmd_tokenize : {status}");
                var needed = chunks.CountTokens() + (ulong)maxTokens + 16;
                if (needed <= _context.ContextSize) return chunks;
                if (needed <= MaxContext)
                {
                    Grow();
                    return chunks;
                }
                chunks.Dispose();
                var first = kept.FindIndex(t => t.Role == "user");
                if (first < 0 || kept.Count - first < 4)
                {
                    throw new ArgumentException(L.T("Demande trop longue pour le modèle intégré."));
                }
                kept.RemoveRange(first + 1, 2);
            }
        }

        private void Grow()
        {
            _context.Dispose();
            _parameters.ContextSize = MaxContext;
            try
            {
                _context = _weights.CreateContext(_parameters);
            }
            catch (RuntimeError)
            {
                _parameters.ContextSize = DefaultContext;
                _context = _weights.CreateContext(_parameters);
                throw new ArgumentException(L.T("Demande trop longue pour le modèle intégré."));
            }
        }

        private string BuildPrompt(IReadOnlyList<ChatTurn> turns, bool withImage)
        {
            var template = new LLamaTemplate(_weights) { AddAssistant = true };
            foreach (var turn in turns)
            {
                var content = Neutralize(turn.Content, _marker);
                if (withImage && turn.Role == "user")
                {
                    content = _marker + "\n" + content;
                    withImage = false;
                }
                template.Add(turn.Role, content);
            }
            return Encoding.UTF8.GetString(template.Apply());
        }

        private static DefaultSamplingPipeline CreateSampler(ChatOptions options)
        {
            var grammar = options.JsonSchema is { } schema ? JsonSchemaGrammar.TryConvert(schema) : null;
            return new DefaultSamplingPipeline
            {
                // Réglages conseillés par les auteurs de Qwen3-VL, avec la pénalité de répétition habituelle de LM Studio.
                Temperature = (float)(options.Temperature ?? 0.7),
                TopP = 0.8f,
                TopK = 20,
                MinP = 0,
                RepeatPenalty = (float)(options.RepeatPenalty ?? 1.1),
                Grammar = grammar is null ? null : new Grammar(grammar, "root"),
            };
        }

        public void Dispose()
        {
            _context.Dispose();
            _projector.Dispose();
            _weights.Dispose();
        }
    }

    /// <summary>
    /// Retire d'un texte ce qui aurait un sens pour le moteur (balises de rôle, emplacement de l'image) : une légende ou une
    /// question ne doit pas pouvoir se faire passer pour une consigne du système.
    /// </summary>
    internal static string Neutralize(string text, string marker) =>
        text.Replace(marker, string.Empty, StringComparison.Ordinal).Replace("<|", "< |", StringComparison.Ordinal);

    /// <summary>Le modèle d'embeddings en mémoire.</summary>
    private sealed class EmbeddingModel : IDisposable
    {
        private readonly LLamaWeights _weights;
        private readonly LLamaEmbedder _embedder;

        public EmbeddingModel(string id, string path, int gpuLayers)
        {
            Id = id;
            var parameters = new ModelParams(path)
            {
                ContextSize = EmbeddingContext,
                BatchSize = EmbeddingContext,
                UBatchSize = EmbeddingContext,
                GpuLayerCount = gpuLayers,
                Embeddings = true,
            };
            _weights = LLamaWeights.LoadFromFile(parameters);
            try
            {
                _embedder = new LLamaEmbedder(_weights, parameters, keepContextAlive: true);
            }
            catch
            {
                _weights.Dispose();
                throw;
            }
        }

        public string Id { get; }

        public float[] Embed(string text, CancellationToken token)
        {
            text = string.IsNullOrWhiteSpace(text) ? " . " : text;
            // Texte plus long que le contexte : le début suffit pour la recherche.
            for (var tokens = Count(text); tokens > EmbeddingContext; tokens = Count(text))
            {
                text = text[..Math.Max(1, (int)(text.Length * (EmbeddingContext * 0.95 / tokens)))];
            }
            return _embedder.GetEmbeddings(text, token).GetAwaiter().GetResult()[0];
        }

        private int Count(string text) => _weights.Tokenize(text, true, true, Encoding.UTF8).Length;

        public void Dispose()
        {
            _embedder.Dispose();
            _weights.Dispose();
        }
    }
}
