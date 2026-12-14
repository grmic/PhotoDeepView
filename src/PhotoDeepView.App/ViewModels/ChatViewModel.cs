using PhotoDeepView.Core.Localization;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.App.ViewModels;

public sealed record ChatLine(string Author, string Text, bool IsUser);

/// <summary>
/// Fenêtre de chat : instructions libres envoyées au modèle au sujet d'une photo.
/// Une réponse n'est écrite dans la base que si l'utilisateur clique « Enregistrer ».
/// </summary>
public partial class ChatViewModel(
    Func<string> databasePath,
    Func<VisionSettings> settingsProvider,
    Func<long, Task> selectPhoto,
    Action onAnnotationSaved) : ViewModelBase
{
    private static readonly HttpClient Http = PhotoDeepView.Core.Platform.HttpClients.Create(TimeSpan.FromMinutes(5));
    private PhotoChatSession? _session;
    private VisionSettings? _sessionSettings;
    private CancellationTokenSource? _cts;

    public ObservableCollection<ChatLine> Lines { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    public partial string Input { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand), nameof(SaveAnswerCommand), nameof(StopCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingAnswer))]
    [NotifyCanExecuteChangedFor(nameof(SaveAnswerCommand), nameof(DiscardAnswerCommand))]
    public partial string? PendingAnswer { get; set; }

    public bool HasPendingAnswer => PendingAnswer is not null;

    [ObservableProperty] public partial string PendingTitle { get; set; } = L.T("Réponse du modèle");
    [ObservableProperty] public partial string Header { get; private set; } = L.T("Sélectionnez une photo, ou citez son nom de fichier dans votre message.");

    private PhotoRecord? _photo;
    private string? _pendingPrompt;

    /// <summary>Change la photo discutée : nouvelle conversation.</summary>
    public void SetPhoto(PhotoRecord? photo)
    {
        if (photo?.Id == _photo?.Id) return;
        _photo = photo;
        _session = null;
        Lines.Clear();
        PendingAnswer = null;
        Header = photo is null
            ? L.T("Sélectionnez une photo, ou citez son nom de fichier dans votre message.")
            : L.F("Conversation au sujet de {0}", photo.FileName);
    }

    private bool CanSend() => !IsBusy && !string.IsNullOrWhiteSpace(Input);

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        var message = Input.Trim();

        // Un nom de fichier cité dans le message (« IMG3456.jpg ») désigne la photo.
        var names = PhotoChatSession.FindFileNames(message);
        if (names.Count > 0 && !string.Equals(names[0], _photo?.FileName, StringComparison.OrdinalIgnoreCase))
        {
            using var db = new PhotoDatabase(databasePath());
            var matches = db.FindByFileName(names[0]);
            if (matches.Count == 0)
            {
                Lines.Add(new ChatLine("PhotoDeepView", L.F("Aucune photo indexée ne s'appelle {0}.", names[0]), false));
                return;
            }
            if (matches.Count > 1)
            {
                Lines.Add(new ChatLine("PhotoDeepView",
                    L.F("{0} photos s'appellent {1}. Sélectionnez la bonne dans la liste, puis renvoyez votre message.", matches.Count, names[0]), false));
                return;
            }
            await selectPhoto(matches[0].Id);
        }

        if (_photo is null)
        {
            Lines.Add(new ChatLine("PhotoDeepView", L.T("Sélectionnez d'abord une photo dans la liste."), false));
            return;
        }

        var settings = settingsProvider();
        if (_session is null || settings != _sessionSettings)
        {
            _session = new PhotoChatSession(VisionClientFactory.CreateInteractive(Http, settings), new MagickImagePreparer(settings.EffectiveImageMaxSide), _photo, settings.ChatPrompt);
            _sessionSettings = settings;
        }

        Input = string.Empty;
        PendingAnswer = null;
        Lines.Add(new ChatLine("Vous", message, true));
        IsBusy = true;
        _cts = new CancellationTokenSource();
        try
        {
            var answer = await _session.SendAsync(message, _cts.Token);
            if (answer.OffTopic)
            {
                // Hors sujet : réponse affichée, jamais proposée à l'enregistrement.
                Lines.Add(new ChatLine(L.F("{0} · hors sujet", settings.Model), answer.Text, false));
                return;
            }
            Lines.Add(new ChatLine(settings.Model, answer.Text, false));
            _pendingPrompt = message;
            PendingTitle = SuggestTitle(message);
            PendingAnswer = answer.Text;
        }
        catch (OperationCanceledException)
        {
            Lines.Add(new ChatLine("PhotoDeepView", L.T("Demande annulée."), false));
        }
        catch (Exception ex)
        {
            Lines.Add(new ChatLine("PhotoDeepView", L.F("Erreur : {0}", ex.Message), false));
        }
        finally
        {
            IsBusy = false;
            _cts.Dispose();
            _cts = null;
        }
    }

    private bool CanStop() => IsBusy;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop() => _cts?.Cancel();

    private bool CanSave() => !IsBusy && PendingAnswer is not null;

    /// <summary>L'utilisateur valide : la réponse (éventuellement corrigée) est enregistrée dans la base.</summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private void SaveAnswer()
    {
        if (_photo is null || PendingAnswer is null) return;
        using (var db = new PhotoDatabase(databasePath()))
        {
            db.AddAnnotation(_photo.Id, string.IsNullOrWhiteSpace(PendingTitle) ? L.T("Réponse du modèle") : PendingTitle.Trim(),
                _pendingPrompt ?? string.Empty, PendingAnswer.Trim(), _sessionSettings?.Model);
        }
        Lines.Add(new ChatLine("PhotoDeepView", L.F("Réponse enregistrée dans la fiche sous « {0} ».", PendingTitle), false));
        PendingAnswer = null;
        onAnnotationSaved();
    }

    private bool CanDiscard() => PendingAnswer is not null;

    [RelayCommand(CanExecute = nameof(CanDiscard))]
    private void DiscardAnswer() => PendingAnswer = null;

    private static string SuggestTitle(string prompt)
    {
        var p = prompt.ToLowerInvariant();
        if (p.Contains("critique")) return L.T("Critique artistique");
        if (p.Contains("mots-clés") || p.Contains("mots clés") || p.Contains("keywords")) return L.T("Mots-clés");
        if (p.Contains("titre") || p.Contains("title")) return L.T("Titre");
        if (p.Contains("légende") || p.Contains("caption")) return L.T("Légende");
        return L.T("Réponse du modèle");
    }
}
