namespace PhotoDeepView.Core.Embedded;

public enum EmbeddedModelKind
{
    /// <summary>Regarde les photos : descriptions, chat, analyse détaillée.</summary>
    Vision,

    /// <summary>Transforme un texte en vecteur : recherche en langage naturel.</summary>
    Embedding,
}

/// <summary>Un fichier à télécharger. La taille et l'empreinte sont fixées ici : un autre contenu est refusé.</summary>
public sealed record EmbeddedModelFile(string Name, Uri Url, long Size, string Sha256);

/// <summary>Un modèle que PhotoDeepView sait télécharger et faire tourner lui-même (2.12).</summary>
/// <param name="Id">Identifiant enregistré dans les réglages et dans les fiches (« modèle qui a écrit la description »).</param>
/// <param name="Weights">Le modèle (GGUF).</param>
/// <param name="Projector">Le module de vision (mmproj), pour un modèle vision.</param>
/// <param name="Layers">Nombre de couches, pour n'en confier qu'une partie à une petite carte graphique.</param>
/// <param name="WorkingMemory">Mémoire de travail en plus des fichiers (contexte et calculs), en octets.</param>
public sealed record EmbeddedModel(string Id, string Name, EmbeddedModelKind Kind, EmbeddedModelFile Weights, EmbeddedModelFile? Projector,
    int Layers, long WorkingMemory, string License, Uri Page)
{
    public IReadOnlyList<EmbeddedModelFile> Files => Projector is null ? [Weights] : [Weights, Projector];

    public long DownloadSize => Files.Sum(f => f.Size);

    /// <summary>Mémoire occupée quand le modèle travaille (mémoire vive, ou mémoire de la carte graphique).</summary>
    public long MemoryNeeded => DownloadSize + WorkingMemory;
}
