namespace PhotoDeepView.Core.Models;

/// <summary>Une réponse du modèle obtenue dans le chat, enregistrée après validation par l'utilisateur.</summary>
/// <param name="Title">Intitulé choisi par l'utilisateur, ex. « Critique artistique ».</param>
/// <param name="Prompt">Consigne envoyée au modèle.</param>
/// <param name="Content">Réponse du modèle, éventuellement corrigée par l'utilisateur.</param>
public sealed record Annotation(
    long Id,
    long PhotoId,
    string Title,
    string Prompt,
    string Content,
    string? Model,
    DateTimeOffset CreatedUtc);
