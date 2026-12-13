using CommunityToolkit.Mvvm.ComponentModel;
using PhotoDeepView.Core.Settings;

namespace PhotoDeepView.App.ViewModels;

/// <summary>Un dossier de photos de la liste à indexer, avec son option « sous-dossiers ».</summary>
public partial class PhotoFolderItem(PhotoFolderSetting setting, Action changed) : ViewModelBase
{
    public string Path { get; } = setting.Path;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Missing))]
    public partial bool IncludeSubfolders { get; set; } = setting.IncludeSubfolders;

    /// <summary>Dossier introuvable (disque débranché…) : il sera ignoré par l'indexation.</summary>
    public bool Missing => !Directory.Exists(Path);

    partial void OnIncludeSubfoldersChanged(bool value) => changed();

    public PhotoFolderSetting ToSetting() => new(Path, IncludeSubfolders);
}
