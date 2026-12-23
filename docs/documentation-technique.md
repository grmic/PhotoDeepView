# PhotoDeepView : documentation technique

_Version 2.13.0, schéma de base 34, décembre 2026. Rédigée à partir du code source de la branche `main`._

Ce document décrit le fonctionnement interne de PhotoDeepView : architecture, traitements, dépendances, fichiers de configuration, modèle de données, compilation, tests, publication et sécurité. Il s'adresse aux développeurs et aux utilisateurs avancés. Pour se servir du logiciel, voir le [guide utilisateur](guide-utilisateur.md). Les détails des algorithmes (seuils de recherche, signatures visuelles, regroupement des visages…) sont dans les [notes d'architecture](architecture.md).

## Sommaire

1. [Vue d'ensemble](#1-vue-densemble)
2. [Organisation du code](#2-organisation-du-code)
3. [Dépendances](#3-dépendances)
4. [Fichiers et dossiers de l'application](#4-fichiers-et-dossiers-de-lapplication)
5. [Réglages : settings.json](#5-réglages--settingsjson)
6. [Modèle de données](#6-modèle-de-données)
7. [Migrations et sauvegardes](#7-migrations-et-sauvegardes)
8. [Indexation d'une photo](#8-indexation-dune-photo)
9. [Modèle vision : Ollama et API compatible OpenAI](#9-modèle-vision--ollama-et-api-compatible-openai)
10. [Recherche](#10-recherche)
11. [Lightroom Classic](#11-lightroom-classic)
12. [Autres modules](#12-autres-modules)
13. [Indexation des sites web](#13-indexation-des-sites-web)
14. [Tâches de fond, priorités et parallélisme](#14-tâches-de-fond-priorités-et-parallélisme)
15. [Réseau et confidentialité](#15-réseau-et-confidentialité)
16. [Sécurité](#16-sécurité)
17. [Traduction de l'interface](#17-traduction-de-linterface)
18. [Compiler, tester, publier](#18-compiler-tester-publier)
19. [Dépannage](#19-dépannage)

---

## 1. Vue d'ensemble

PhotoDeepView est une application de bureau (macOS sur puce Apple, Windows 10/11 ; Linux compile mais n'est pas suivi) qui :

1. parcourt un ou plusieurs dossiers de photos (JPEG, PNG, WebP, HEIC, TIFF, RAW) ;
2. lit toutes les métadonnées (EXIF, IPTC, XMP, GPS…) ;
3. fait décrire chaque image par un **modèle vision** : intégré à l'application (llama.cpp via LLamaSharp, depuis la 2.12), ou servi par Ollama, LM Studio ou toute API compatible OpenAI, sur l'ordinateur ou le réseau local ;
4. calcule sur l'ordinateur, sans IA : couleur ou noir et blanc, empreinte visuelle, signature visuelle, couleurs dominantes, visages, nature de l'image (photo, illustration, capture d'écran, image IA…) ;
5. retrouve les **catalogues Lightroom Classic** (`.lrcat`) qui référencent la photo ;
6. enregistre tout dans **une seule base SQLite**, interrogeable en texte libre (FTS5) ou en langage naturel (embeddings).

Principes qui guident tout le code :

- **Les photos ne sont jamais modifiées.** Ni les fichiers, ni leurs métadonnées, ni les catalogues Lightroom (ouverts en lecture seule). Le logiciel ne supprime aucun fichier de photo.
- **Rien ne part sur Internet.** Les images ne vont qu'aux serveurs d'IA choisis par l'utilisateur. Seules exceptions, toutes déclenchées par l'utilisateur : la recherche de mise à jour (GitHub), le téléchargement d'un modèle intégré (Hugging Face) et l'indexation d'un site web.
- **Le travail humain ne dépend jamais de l'IA.** Une fiche modifiée à la main n'est jamais écrasée par une réindexation ou une réponse de l'IA arrivée entre-temps ; tout ce que l'utilisateur a fait lui-même (noms, corrections, séries, mots-clés, ventes…) est sauvegardé chaque jour dans un fichier JSON à part et peut être réappliqué.
- **Reprise possible à tout moment.** Chaque photo est enregistrée dès qu'elle est traitée ; un arrêt ne perd que la photo en cours.

```
            ┌──────────────── PhotoDeepView.App (Avalonia, MVVM) ────────────────┐
            │  Fenêtres, ViewModels, vignettes, bandeau des tâches, paramètres    │
            └───────────────────────────────┬────────────────────────────────────┘
                                            │ appelle
            ┌───────────────────────────────▼────────────────────────────────────┐
            │                PhotoDeepView.Core (aucune dépendance à l'UI)        │
            │  Scanning · Metadata · Imaging · Vision · Search · Faces · Lightroom │
            │  Duplicates · Similarity · Keywords · Series · Export · Web · Backup │
            │  Embedded (llama.cpp) · Nature · Comparison · Diagnostics            │
            │                         Storage (PhotoDatabase)                      │
            └──────┬──────────────┬──────────────┬───────────────┬───────────────┘
                   │              │              │               │
             Base SQLite     IA : modèle     Catalogues      Fichiers photo
             (.db, WAL)     intégré ou       Lightroom       (lecture seule)
                            serveurs (Ollama, (lecture seule)
                            LM Studio…)
```

## 2. Organisation du code

```
PhotoDeepView.slnx                Solution (format .slnx)
Directory.Build.props             Version (2.13.0), net10.0, Nullable, avertissements = erreurs
Directory.Build.targets           RuntimeIdentifier = celui de la machine qui compile
global.json                       SDK 10.0.100 (rollForward latestFeature), runner de tests MTP
src/
  PhotoDeepView.Core/             Toute la logique, sans interface
  PhotoDeepView.App/              Interface Avalonia (exécutable « PhotoDeepView »)
tests/
  PhotoDeepView.Core.Tests/       Tests xUnit v3 du noyau (images de test et mini-modèle GGUF dans Assets/)
  PhotoDeepView.App.Tests/        Tests de l'interface : la vraie fenêtre principale, sans écran (Avalonia Headless)
tools/
  PhotoDeepView.Screenshots/      Refait les captures d'écran de la documentation (Avalonia Headless)
packaging/
  macos/Info.plist, .icns         Paquet .app
  icon/                           Icône (© Micg, hors licence MIT) et script make-icons.py
  release-notes.md                Modèle des notes de version
.github/workflows/                ci.yml (tests), release.yml (versions publiées)
docs/                             Documentation en français ; docs/en en anglais
```

### 2.1 Noyau : `src/PhotoDeepView.Core`

| Dossier | Rôle |
|---|---|
| `IndexingPipeline.cs` | Enchaînement des étapes pour chaque photo (section 8). |
| `DamagedFiles.cs` | Fichiers vides ou abîmés (début rempli de zéros), signalés une fois puis ignorés tant qu'ils ne changent pas. |
| `PauseController.cs`, `PhotoRedescriber.cs` | Pause entre deux photos ; « Redécrire avec le prompt actuel ». |
| `Scanning/` | `PhotoScanner` (parcours, plusieurs dossiers, dédoublonnage), `SupportedFormats`, `FolderWatcher` (surveillance), `ScanRules` (dossiers de logiciels et de système, petites images ignorés). |
| `Hashing/` | `FileHasher` : SHA-256 du fichier. |
| `Metadata/` | `PhotoMetadataReader` (MetadataExtractor), `MetadataQuery` (tri et filtre du tableau). |
| `Imaging/` | `MagickImagePreparer` (image envoyée au modèle), `EmbeddedJpegExtractor` (aperçu des RAW), `ThumbnailCache`, `ColorAnalyzer`, `MagickSecurity`. |
| `ColorAnalysis/` | `DominantColors` (k-moyennes en Lab) et recherche par couleur. |
| `Vision/` | Clients `OllamaVisionClient` et `OpenAiCompatibleVisionClient`, `ResilientVisionClient` et `ServerHealth` (reconnexion, attente d'un serveur injoignable), `PromptBuilder`, `PhotoChatSession`, `VisionServerProbe`, `VisionClientFactory`, `VisionSettings`. |
| `Embedded/` | Modèle intégré (2.12) : `EmbeddedEngine` (llama.cpp via LLamaSharp), `EmbeddedModelCatalog` (modèles proposés, adresses et empreintes figées), `EmbeddedModelManager` et `ModelDownloader` (téléchargement à la demande, reprise, contrôle SHA-256), `EmbeddedModelAdvisor` et `MachineInfo` (conseil selon la mémoire et la carte graphique), `JsonSchemaGrammar` (schéma JSON → grammaire GBNF), `NativeRuntime` (Metal, Vulkan ou processeur), `CrashGuard`. |
| `Nature/` | Nature de l'image (2.10) : `NatureFromMetadata` (EXIF, IPTC, C2PA, logiciel, nom, format), `ImageLook` (analyse des pixels), `NatureAnswer` (ligne « NATURE: » ajoutée par le modèle). |
| `Comparison/` | `DescriptionProposer` (nouvelle description proposée par un autre modèle, à comparer), `WordDiff` (comparaison mot à mot). |
| `Content/` | `ContentAnalyzer` (analyse détaillée : inventaire JSON des éléments visibles), `PhotoElements`. |
| `Search/` | Embeddings (`EmbeddingClient`, `EmbeddingIndexer`, `EmbeddingServerProbe`, `LmStudioLoader`), `SemanticSearch`, `SemanticText`, `QueryPlan`/`QueryInterpreter`, `CriteriaCheck`, `AiReranker`, `VisualReranker`, lexique français ; `Filters/` (langage de filtres `?`, 2.7), `TechnicalFilter`/`TechnicalInfo` (recherche avancée : objectif, focale, ISO…). |
| `Faces/` | `FaceAnalyzer` (SCRFD + ArcFace via FaceAiSharp), `FaceClustering`, `PersonQuery`, `OnnxTelemetry`. |
| `Duplicates/` | `VisualFingerprint` (dHash 64 bits + netteté), `DuplicateFinder`. |
| `Similarity/` | `ImageSignature` (159 valeurs), `SimilarPhotoFinder` (photos semblables, recherche par image). |
| `Lightroom/` | `LightroomCatalogReader`, `LightroomIndex`, `PathNormalizer`. |
| `Keywords/` | `KeywordParser` (ligne « Mots-clés » des descriptions, mots-clés IPTC/XMP). |
| `Series/` | `SessionSuggester` (séances), `ExhibitionOrder` (ordre d'accrochage). |
| `Publishing/` | Textes de publication : légende, réseaux sociaux, texte alternatif. |
| `Translation/` | `DescriptionTranslator` (traduction des descriptions, texte seul). |
| `Sales/` | Tirages et ventes, contrôle des éditions limitées. |
| `Timeline/` | `TimelineBuilder` (frise années / mois / jours). |
| `Files/` | `VolumeInfo` (disques externes), `FileChecker` (en ligne, hors ligne, introuvable, fichiers déplacés). |
| `Locations/` | Filtre « Emplacements » (dossiers, disques, sites web). |
| `Web/` | Indexation de sites web (section 13). |
| `Export/` | Planche-contact PDF, CSV, mini-site HTML, copie de fichiers. |
| `Backup/` | Archive `.pdvarchive` (`DatabaseArchive`, chiffrement `ArchiveCrypto`, anonymisation), `PathRemapper` et `LocationMapping` (chemins Mac ↔ Windows, autre disque), `HumanWork` et `HumanWorkBackup` (travail humain en JSON). |
| `Background/` | `BatchRunner` (tâches photo par photo avec reprise), `ModelGate` (priorité utilisateur), `DescriptionPriority` (file de priorités de la description), `AnalysisPlan` (clic droit › Analyse par l'IA), `ModelBenchmark` et `ThroughputMeter` (vitesse des serveurs). |
| `Diagnostics/` | `ErrorLog` (journal quotidien des erreurs), `ErrorText` (cause courte affichée). |
| `Updates/` | `UpdateChecker` (Releases GitHub, à la demande). |
| `Settings/` | `AppSettings`, `SettingsStore`. |
| `Storage/` | `PhotoDatabase`, classe partielle répartie par sujet : `.Browse`, `.Filter`, `.Tech`, `.Keywords`, `.Series`, `.Web`, `.Prints`, `.Publishing`, `.Translations`, `.Nature`, `.Proposals`, `.Versions`, `.HumanWork`, `.Trash`, `.FileStates`, `.Damaged`, `.Priority`, `.QuickPass`, `.SavedQueries`, `.Timings`, `.Statistics`, `.Transfer`, `.Anonymize`, `.ImportChecks`. |
| `Localization/` | `L.T` / `L.F` et dictionnaire `English.cs`. |
| `Platform/` | `HttpClients` (clients HTTP plafonnés), `FileLauncher` (ouvrir, afficher dans le Finder / l'Explorateur), `SleepInhibitor` (pas de mise en veille pendant une tâche). |
| `Models/` | `PhotoRecord`, `Annotation`, `LightroomReference`, `MetadataEntry`, `SmartCollection`. |

### 2.2 Interface : `src/PhotoDeepView.App`

- **MVVM** avec CommunityToolkit.Mvvm (`[ObservableProperty]`, `[RelayCommand]`). `MainViewModel` est découpé en fichiers partiels par sujet (`.Browse`, `.Filters`, `.Advanced`, `.QuickPass`, `.Priority`, `.Analysis`, `.Compare`, `.Embedded`, `.HumanWork`, `.Nature`, `.Monitoring`, `.Reliability`, `.Share`, `.Mapping`, `.Web`, `.Locations`, `.Similar`, `.Series`, `.Sales`, `.Publishing`, `.Colors`, `.Files`).
- **Fenêtres** (`Views/`) : principale, paramètres, fiche, chat, doublons, personnes, export, visionneuse, statistiques, séries, mots-clés, vérification des fichiers, frise, recherche par couleur, textes de publication, ordre d'exposition, tirages, ventes, traduction, sites web, import et partage d'archive, recherche avancée, aide du langage de filtres, priorités de l'IA, analyse par l'IA, comparaison des descriptions, performances des modèles, modèles intégrés, travail humain, corbeille, emplacements des photos, mise à jour, à propos. Les plus récentes sont écrites en C# seul (sans `.axaml`).
- `Controls/VirtualizingWrapPanel` : grille de vignettes virtualisée (seules les rangées visibles ont un contrôle).
- `Resources/Strings.resx` (français, langue neutre) et `Strings.en.resx` : textes de l'interface.
- `Program.Main` applique d'abord les règles de sécurité d'ImageMagick, coupe la télémétrie d'ONNX Runtime, puis traite `--self-test` ou lance l'interface.
- `SelfTest.cs` : `PhotoDeepView --self-test [fichier]` vérifie que Magick.NET, SQLite, QuestPDF et les modèles ONNX des visages se chargent (utilisé par la chaîne de publication).
- `Errors.cs` : une erreur imprévue est écrite dans le journal (`logs/` du dossier des données) au lieu de fermer l'application ; Aide › Journal des erreurs l'affiche.

## 3. Dépendances

### 3.1 Environnement

| Élément | Version | Remarque |
|---|---|---|
| SDK .NET | 10.0.100 ou plus récent (10.0.x) | Fixé par `global.json` (`rollForward: latestFeature`). .NET 10 est une version LTS. |
| Langage | C# `latest` | `Nullable` activé, `TreatWarningsAsErrors`. |
| Systèmes | macOS 14+ (arm64), Windows 10/11 (x64) | Binaires natifs fournis par les paquets NuGet. |

### 3.2 Paquets NuGet

| Paquet | Version | Projet | Usage | Licence |
|---|---|---|---|---|
| Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent2, Avalonia.Fonts.Inter | 12.2.1 | App | Interface multiplateforme, thème Fluent 2, police Inter | MIT (police : OFL 1.1) |
| AvaloniaUI.DiagnosticsSupport | 2.2.3 | App | Outils de développement, en Debug seulement | MIT |
| CommunityToolkit.Mvvm | 8.4.2 | App | MVVM (générateurs de code) | MIT |
| Microsoft.Data.Sqlite | 10.0.16 | Core | SQLite avec FTS5 (SQLite fourni par SQLitePCLRaw) | MIT |
| MetadataExtractor | 2.10.0 | Core | EXIF, IPTC, XMP, GPS, ICC, notes des fabricants | Apache 2.0 |
| Magick.NET-Q8-AnyCPU | 15.1.2 | Core | Décodage HEIC, TIFF, RAW (LibRaw), redimensionnement, JPEG | Apache 2.0 / licence ImageMagick |
| FaceAiSharp.Bundle | 0.6.38 | Core | Détection (SCRFD) et signature (ArcFace) des visages, modèles inclus | MIT ; modèles InsightFace : usage non commercial |
| Microsoft.ML.OnnxRuntime | 1.32.0 | Core | Exécution des modèles de visages | MIT |
| AngleSharp | 1.11.1 | Core | Lecture HTML des sites web (sans JavaScript) | MIT |
| LLamaSharp, LLamaSharp.Backend.Cpu | 1.1.2 | Core | Modèle intégré : llama.cpp (le paquet Cpu contient aussi Metal pour les Mac Apple Silicon) | MIT |
| LLamaSharp.Backend.Vulkan.Windows | 1.1.2 | Core | Carte graphique sous Windows (NVIDIA, AMD, Intel), seulement pour `win-x64` | MIT |
| QuestPDF | 2026.9.2 | Core | Planche-contact PDF | Licence Community (gratuite pour les particuliers, l'open source et les entreprises de moins d'un million de dollars de chiffre d'affaires) |
| xunit.v3 / xunit.runner.visualstudio | 4.0.4 / 4.0.2 | Tests | Tests unitaires (Microsoft Testing Platform) | Apache 2.0 |
| Avalonia.Headless, Avalonia.Skia | 12.2.1 | Screenshots, tests de l'interface | Captures d'écran sans écran | MIT |

La liste des licences est tenue dans [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md). Pour mettre un paquet à jour : modifier sa version dans le `.csproj`, compiler, lancer les tests, puis vérifier `--self-test` sur une version publiée (les bibliothèques natives changent souvent).

### 3.3 Modèles d'IA

| Besoin | Serveur | Appels | Exemples de modèles |
|---|---|---|---|
| Tout ce qui suit, sans autre logiciel | **Modèle intégré** (2.12), téléchargé à la demande depuis Hugging Face dans `modeles/` | appels directs à llama.cpp | Qwen3-VL 2B, 4B ou 8B Instruct (GGUF Q4_K_M + projecteur mmproj Q8_0) pour les photos ; bge-m3 Q8_0 (GPUStack) pour la recherche |
| Description, chat, analyse détaillée, interprétation des recherches, relecture, traduction, textes de publication | **Ollama** (port 11434) ou serveur **compatible OpenAI** : LM Studio (port 1234), llama.cpp, vLLM, LocalAI | voir section 9 | modèle vision : `qwen2.5vl:7b` (valeur par défaut), Qwen3-VL, Gemma 3… |
| Recherche en langage naturel | même serveur ou un autre | `POST /api/embed` (Ollama), `POST /v1/embeddings` | multilingue de préférence : bge-m3 (version GGUF dans LM Studio), nomic, e5 |

Les modèles d'Ollama ou de LM Studio sont installés par l'utilisateur dans ces logiciels, sous leur propre licence. Les modèles intégrés ne sont téléchargés que sur demande (Fichier › Modèles d'IA intégrés…, proposé une fois au premier lancement) : adresse figée sur un identifiant de version du dépôt Hugging Face et empreinte SHA-256 contrôlée, reprise d'un téléchargement interrompu. Le moteur vérifie la mémoire libre avant le chargement et libère le modèle après 10 minutes sans utilisation ; il utilise Metal sur Mac Apple Silicon, Vulkan sous Windows si la carte le permet, sinon le processeur (très lent). Les seuls modèles livrés avec l'application sont ceux des visages (SCRFD et ArcFace, dans les paquets NuGet, copiés dans `bin/onnx`).

## 4. Fichiers et dossiers de l'application

### 4.1 Dossier des données

Le dossier des données est `Environment.SpecialFolder.LocalApplicationData` + `PhotoDeepView` (`SettingsStore.DefaultDataFolder`). La variable d'environnement `PHOTODEEPVIEW_DATA_FOLDER` le remplace (utilisée par les tests de l'interface pour ne jamais toucher la vraie base).

| Système | Chemin |
|---|---|
| macOS | `~/Library/Application Support/PhotoDeepView/` |
| Windows | `%LOCALAPPDATA%\PhotoDeepView\` (en général `C:\Users\<nom>\AppData\Local\PhotoDeepView\`) |
| Linux | `~/.local/share/PhotoDeepView/` |

Contenu :

| Fichier ou dossier | Rôle | Peut-on le supprimer ? |
|---|---|---|
| `settings.json` | Réglages (section 5). Écrit dans `settings.json.tmp` puis renommé. | Oui : les réglages par défaut reviennent. |
| `settings.json.illisible-AAAAMMJJ-HHMMSS` | Fichier de réglages illisible mis de côté au lieu d'être écrasé. | Oui, après en avoir récupéré ce qui sert. |
| `photodeepview.db` | Base par défaut, si l'utilisateur n'en a pas choisi une autre. | Non (c'est l'index). |
| `photodeepview.db-wal`, `-shm` | Journal SQLite (mode WAL), vidé à la fermeture. | Non pendant que l'application tourne. |
| `thumbnails/<sha256>-192.jpg`, `-512.jpg` | Vignettes de la liste et de la grille, nommées par l'empreinte du fichier (une photo déplacée garde sa vignette). | Oui : elles sont recréées. |
| `previews/<sha256>-1600.jpg` | Aperçus des photos de disques externes, pour les consulter disque débranché (réglage `OfflinePreviews`). | Oui, mais les photos hors ligne n'auront plus d'aperçu. |
| `logs/photodeepview-AAAA-MM-JJ.log` | Journal des erreurs, un fichier par jour (10 Mo au plus), gardé 14 jours. | Oui. |
| `modeles/<id>/*.gguf` | Modèles intégrés téléchargés (réglage `EmbeddedModelsFolder` pour un autre dossier). Plusieurs Go. | Oui, depuis la fenêtre des modèles intégrés. |
| `modele-en-chargement.txt` | Présent seulement pendant le chargement d'un modèle intégré : resté après un plantage, il empêche de recharger le même modèle tout seul. | Oui. |

### 4.2 À côté de chaque base

Une base peut être placée n'importe où (menu Fichier › Nouvelle base / Ouvrir une base). À côté d'elle :

| Fichier | Rôle |
|---|---|
| `<base>.db-wal`, `<base>.db-shm` | Journal SQLite. |
| `<base>.db.v<N>.bak` (ou `.v<N>-<n>.bak`) | Copie complète faite avant de faire passer la base du schéma N au schéma actuel. Jamais écrasée. |
| `<base>-web/<site>/<16 hex>/<nom>.<ext>` | Cache des images des sites web indexés (section 13). Le dossier `<site>` est l'hôte (et le port, et le chemin de départ s'il y en a un). |
| `<base>-travail-humain/travail-humain-*.json` | Sauvegarde automatique du travail humain (réglage `HumanWorkAutoBackup`), un fichier par jour s'il a changé, 30 jours gardés. Dossier modifiable (`HumanWorkBackupFolder`). |

Évitez de placer la base dans un dossier synchronisé (kDrive, Dropbox, iCloud, OneDrive) : la synchronisation d'un fichier SQLite ouvert, avec son journal WAL, peut l'abîmer.

### 4.3 Fichiers produits à la demande

- **Archive** `.pdvarchive` (Fichier › Sauvegarder / transférer) : zip contenant `PhotoDeepView.db` (copie cohérente par l'API de sauvegarde SQLite) et `manifest.json` (`format`, `appVersion`, `schema`, `createdUtc`, `platform`, `databaseName`, `photos`, `roots` : dossiers racine et nombre de photos). Les photos ne sont pas dans l'archive. Archive à partager (2.9) : préparée sur une copie, avec en option l'anonymisation (noms des personnes remplacés, chemins réduits), des aperçus de 512 à 1600 px sans métadonnées, et le chiffrement par mot de passe (AES-256-GCM, clé PBKDF2-HMAC-SHA256 à 600 000 itérations, blocs de 1 Mio authentifiés).
- **Travail humain** (Fichier › Travail humain) : export et réimport du fichier JSON, chaque photo reconnue par son SHA-256 plutôt que par son chemin.
- **Exports** : PDF (planche-contact, aussi pour Fichier › Imprimer), CSV (`;` ou `,` selon les réglages régionaux, UTF-8 avec BOM), mini-site HTML (`index.html`, `photos/NNNN.html`, `vignettes/`, `images/`), copie de fichiers (jamais d'écrasement ; `.xmp` et `.aae` en option).
- Fichier temporaire `pdv-lrcat-copy-*` dans le dossier temporaire du système, quand un catalogue Lightroom ouvert doit être copié pour être lu (supprimé aussitôt).

## 5. Réglages : settings.json

Les réglages sont un `record` C# (`Core/Settings/AppSettings.cs`) sérialisé par `System.Text.Json` (indenté, énumérations en texte). Une clé absente prend sa valeur par défaut ; un fichier illisible est mis de côté (`settings.json.illisible-…`) et les réglages par défaut reviennent. On peut éditer le fichier à la main, application fermée.

### 5.1 Clés principales

| Clé | Type | Défaut | Rôle |
|---|---|---|---|
| `Vision` | objet | voir 5.2 | Modèle d'IA principal (intégré ou serveur), langue, prompts. |
| `EmbeddedModelsFolder` | texte | `""` | Dossier des modèles intégrés ; vide = `modeles/` du dossier des données. |
| `EmbeddedModelProposed` | booléen | `false` | La proposition d'installer un modèle intégré a déjà été faite. |
| `ExtraVisionServers` | liste | `[]` | Serveurs d'IA supplémentaires pour les tâches de fond (`Provider`, `Endpoint`, `Model`, `ApiKey`, `Enabled`). Langue, prompts et taille d'image sont repris du serveur principal. |
| `Embedding` | objet | voir 5.3 | Modèle d'embeddings de la recherche en langage naturel. |
| `UiLanguage` | texte | `""` | `fr`, `en`, ou vide pour la langue du système (fr* → français, sinon anglais). |
| `DatabasePath` | texte | `""` | Base ouverte ; vide = `photodeepview.db` du dossier des données. |
| `RecentDatabases` | liste | `[]` | Bases récentes (8 au plus). |
| `PhotoFolders` | liste | `[]` | Dossiers à indexer : `{ "Path": "...", "IncludeSubfolders": true }`. |
| `PhotoFolder`, `IncludeSubfolders` | texte, booléen | `""`, `true` | Ancien réglage à dossier unique, repris si `PhotoFolders` est vide. |
| `WatchFolders` | booléen | `false` | Surveiller les dossiers et indexer les photos ajoutées ou modifiées. |
| `DescribeWithAi` | booléen | `true` | Faire décrire les photos pendant l'indexation. |
| `IndexingMode` | énumération | `QuickThenAi` | `OnePass` (chaque photo décrite avant la suivante), `QuickThenAi` (passe rapide sans IA sur tout, puis l'IA), `QuickOnly` (l'IA plus tard). |
| `QuickPassThreads` | entier | `0` | Photos traitées en même temps sans IA ; 0 = la moitié des cœurs. |
| `ExcludedFolderNames` | liste | node_modules, .git, Program Files, AppData… | Dossiers ignorés par l'indexation (nom seul, casse ignorée). |
| `SkipSoftwareFolders` | booléen | `true` | Ignorer les dossiers qui contiennent un programme (.exe, .dll…) et les paquets .app. |
| `MinImageSide` | entier | `300` | Images plus petites ignorées (côté long, px ; 0 = aucune limite ; jamais les RAW). |
| `DescriptionPriority`, `DescriptionPriorityEnabled`, `PriorityPresets` | objet, booléen, liste | file vide, `true`, `[]` | File de priorités de la description par l'IA et files enregistrées. |
| `PreventSleepDuringTasks` | booléen | `true` | Empêcher la mise en veille pendant une tâche. |
| `ServerWaitMinutes` | entier | `30` | Attente maximale d'un serveur d'IA injoignable avant de le laisser de côté (1 min à 24 h). |
| `HumanWorkAutoBackup`, `HumanWorkBackupFolder` | booléen, texte | `true`, `""` | Sauvegarde quotidienne du travail humain ; dossier vide = à côté de la base. |
| `TrashRetentionDays` | entier | `30` | Jours dans la corbeille avant l'effacement définitif de la fiche (1 à 365). |
| `LocationMappings` | liste | `[]` | Correspondances de dossiers déjà utilisées (ancien → nouveau). |
| `NatureAnalysisDeclined` | booléen | `false` | Ne plus proposer l'analyse de la nature des photos au démarrage. |
| `AnalyzeContentDuringIndexing` | booléen | `false` | Analyse détaillée (inventaire des éléments) pendant l'indexation. |
| `DetectFacesDuringIndexing` | booléen | `true` | Recherche des visages pendant l'indexation. |
| `OfflinePreviews` | booléen | `true` | Garder un aperçu 1600 px des photos de disques externes. |
| `LightroomFolder` | texte | `""` | Dossier où chercher les `.lrcat` (sous-dossiers compris). |
| `LightroomPathMappings` | dictionnaire | `{}` | Correspondances de chemins entre systèmes, ex. `"D:\\Photos": "/Volumes/Photos"`. |
| `NaturalLanguageSearch` | booléen | `true` | Interpréter la saisie comme une phrase. |
| `InterpretQueryWithAi` | booléen | `true` | Le modèle transforme la demande en critères (repli sur des règles). |
| `RerankWithAi` | booléen | `false` | Relecture des meilleurs résultats par le modèle (texte). |
| `RerankVisually` | booléen | `false` | Vérification des meilleurs résultats par le modèle vision (image). |
| `SearchPrecision` | énumération | `Balanced` | Cran du curseur de précision. |
| `ShowThumbnails`, `ThumbnailSize` | booléen, entier | `true`, `64` | Vignettes en mode liste. |
| `ResultsAsGrid`, `GridThumbnailSize` | booléen, entier | `false`, `160` | Mode grille et zoom. |
| `ResultsOrder` | énumération | `TakenDesc` | Ordre de la liste : prise de vue, dossier ou date d'indexation. |
| `FreezeResultsDuringIndexing` | booléen | `false` | « Figer la vue » pendant l'indexation. |
| `TaskBannerCollapsed`, `PhotoFoldersCollapsed` | booléen | `false` | Bandeau de tâche et zone des dossiers repliés. |
| `SlideshowSeconds` | entier | `5` | Durée du diaporama (2 à 60 s). |
| `ExportFields` | liste | `[]` | Attributs des exports, dans l'ordre (clés de `ExportFields`) ; vide = choix par défaut. |
| `ContactSheetLongText` | entier | `2` | Textes longs de la planche-contact : 1 = le début, 2 = en entier. |
| `PublishInstructions`, `PublishLanguage` | texte | `""` | Consignes et langue des textes de publication. |
| `ExhibitionInstructions` | texte | `""` | Consignes pour l'ordre d'exposition. |
| `VerifyWebOriginalsWithAi` | booléen | `true` | Faire confirmer par l'IA les liens probables entre une image du web et son original. |

### 5.2 `Vision`

| Clé | Défaut | Rôle |
|---|---|---|
| `Provider` | `Ollama` | `Ollama`, `OpenAiCompatible` ou `Embedded` (modèle intégré ; `Model` est alors son identifiant, par exemple `qwen3-vl-4b`). |
| `Endpoint` | `http://localhost:11434` | Adresse du serveur (local ou réseau local). |
| `Model` | `qwen2.5vl:7b` | Nom du modèle tel que le serveur le liste. |
| `Language` | `fr` | Langue des descriptions (code BCP 47). |
| `DescriptionPrompt`, `ChatPrompt`, `ElementsPrompt` | `null` | Prompts personnalisés (Paramètres › Prompts) ; `null` = prompt par défaut. Le programme ajoute toujours ce dont il a besoin (ligne « Mots-clés », cadrage, format JSON, règle « hors sujet »). |
| `ApiKey` | `null` | Clé d'API, envoyée en `Authorization: Bearer` aux serveurs compatibles OpenAI. |
| `ImageMaxSide` | `1536` | Côté long de l'image envoyée au modèle, borné de 512 à 4096. |
| `Timeout` | `00:03:00` | Délai maximal d'une réponse. |

### 5.3 `Embedding`

| Clé | Défaut | Rôle |
|---|---|---|
| `SameServerAsVision` | `true` | Reprendre type, adresse et clé du serveur vision. |
| `Provider`, `Endpoint`, `ApiKey` | `OpenAiCompatible`, `http://localhost:1234`, `null` | Serveur propre si `SameServerAsVision` est faux ; `Embedded` avec le modèle `bge-m3` pour le modèle intégré. |
| `Model` | `""` | Modèle d'embeddings ; vide = recherche en langage naturel désactivée. |
| `Timeout` | `00:02:00` | Délai maximal. |

### 5.4 Exemple

```json
{
  "Vision": {
    "Provider": "OpenAiCompatible",
    "Endpoint": "http://localhost:1234",
    "Model": "qwen/qwen3-vl-8b",
    "Language": "fr",
    "ImageMaxSide": 1536,
    "Timeout": "00:03:00"
  },
  "Embedding": { "SameServerAsVision": true, "Model": "text-embedding-bge-m3" },
  "UiLanguage": "",
  "DatabasePath": "/Users/moi/Library/Application Support/PhotoDeepView/photodeepview.db",
  "PhotoFolders": [ { "Path": "/Volumes/Photos/2025", "IncludeSubfolders": true } ],
  "LightroomFolder": "/Users/moi/Pictures/Lightroom",
  "LightroomPathMappings": { "D:\\Photos": "/Volumes/Photos" }
}
```

**Attention :** la clé d'API éventuelle est enregistrée en clair dans ce fichier.

## 6. Modèle de données

### 6.1 Généralités

- **Une seule base SQLite** pour toutes les photothèques. Version du schéma dans `PRAGMA user_version` (actuellement **34**, `PhotoDatabase.SchemaVersion`).
- **Signature** : `PRAGMA application_id = 0x50445642` (« PDVB »). Un fichier SQLite qui n'est pas à PhotoDeepView (un catalogue Lightroom, par exemple) est refusé **avant toute écriture** ; une base d'une version plus récente du logiciel est refusée aussi (`NewerDatabaseException`).
- Connexion : `ForeignKeys = true` (suppressions en cascade), `PRAGMA journal_mode = WAL`, `PRAGMA trusted_schema = OFF` (les déclencheurs et vues d'une base importée ne peuvent pas appeler les fonctions de l'application).
- **Fonctions SQL ajoutées** : `pdv_fold(texte)` (minuscules sans accents, car `COLLATE NOCASE` ne replie que l'ASCII) et `pdv_under(chemin, racine)` (filtre « Emplacements »).
- **Dates** : texte ISO 8601 en UTC (`*_utc`). `taken_at` est l'heure locale de l'appareil (EXIF), comme dans Lightroom.
- **Vecteurs** : BLOB de `float32` normalisés (longueur 1), la similarité cosinus devenant un produit scalaire.
- Chaque tâche de fond parallèle a sa propre connexion ; le mode WAL permet une écriture et plusieurs lectures simultanées.

### 6.2 Schéma relationnel

```
photos ─┬─< metadata               photos ─┬─< faces >── persons
        ├─< lightroom_refs                 │     └─< face_rejections >── persons
        ├─< annotations ── annotations_fts ├─< series_photos >── series
        ├── embeddings (1:1)               ├─< photo_keywords >── keywords ─< keyword_aliases
        ├── photos_fts (index plein texte) │                         └── keywords (parent_id)
        ├─< publish_texts                  ├─< print_records
        ├─< description_translations       ├── photo_tech (1:1), photo_nature (1:1)
        ├── description_proposals (1:1)    ├─< description_history, elements_history
        ├─< pending_faces                  ├── face_groups (par visage)
        │                                  └── web_images (1:1) >── web_sites
                                                 ├─< web_image_pages
                                                 ├─< web_candidates >── photos (candidate_id)
                                                 └── photos (original_id)
tables isolées : exclusions, collections, saved_queries, trash, damaged_files, model_timings
```

### 6.3 Tables

#### `photos` : une ligne par fichier indexé

Les images téléchargées depuis un site web sont aussi des lignes de `photos` (leur chemin est dans le cache web), complétées par `web_images`.

| Colonne | Type | Rôle |
|---|---|---|
| `id` | INTEGER PK | Identifiant. |
| `path` | TEXT UNIQUE | Chemin complet du fichier. |
| `sha256` | TEXT, index | Empreinte du contenu (64 caractères hexadécimaux). Sert à reconnaître une copie ou un déplacement. |
| `size_bytes` | INTEGER | Taille du fichier. |
| `modified_utc` | TEXT | Date de modification du fichier. Avec la taille, dit si la photo a changé. |
| `taken_at` | TEXT | Date de prise de vue (EXIF). |
| `camera_model` | TEXT | Appareil. |
| `latitude`, `longitude` | REAL | Position GPS. |
| `description` | TEXT | Description de l'IA (ou corrigée), avec ses lignes « Sujet principal : » et « Mots-clés : ». |
| `description_language`, `description_model` | TEXT | Langue et modèle de la description. |
| `description_prompt`, `described_utc` | TEXT | Prompt envoyé et date de rédaction (v6). |
| `status` | INTEGER, index | 0 découverte, 1 métadonnées lues, 2 décrite, 9 échec. |
| `updated_utc` | TEXT | Repère d'écriture : l'IA n'écrit que s'il n'a pas changé depuis sa lecture. |
| `user_edited` | INTEGER | 1 = fiche modifiée à la main, protégée lors des réindexations (v2). |
| `color_mode` | INTEGER | 0 non analysée, 1 couleur, 2 noir et blanc, 3 monochrome viré (v3). |
| `elements` | TEXT | Inventaire des éléments visibles, une ligne par catégorie « Catégorie : a, b » (v10). |
| `elements_model`, `elements_utc`, `elements_updated` | TEXT | Modèle, date et repère d'écriture de l'inventaire (v10). |
| `elements_edited` | INTEGER | 1 = inventaire corrigé à la main (v10). |
| `elements_error` | TEXT | Raison d'un échec de l'analyse détaillée (v11). |
| `elements_prompt` | TEXT | Prompt envoyé pour l'analyse détaillée (v22). |
| `phash` | INTEGER | Empreinte visuelle dHash 64 bits (v13, recalculée en v15). |
| `sharpness` | REAL | Netteté (variance du laplacien) (v13). |
| `faces_utc` | TEXT | Date de la recherche des visages (v14). |
| `visual_signature` | BLOB | Signature visuelle de 159 `float32` (v16). |
| `dominant_colors` | TEXT | Couleurs dominantes `RRGGBB:part;…` (v20). |
| `file_state` | INTEGER | État du fichier : 0 disponible, 1 disque hors ligne, 2 introuvable, 3 déplacé (retrouvé ailleurs, à confirmer) (v26). |
| `file_checked_utc` | TEXT | Date de la dernière vérification du fichier (v26). |
| `moved_to` | TEXT | Nouveau chemin proposé pour un fichier déplacé (v26). |
| `indexed_utc` | TEXT | Date de la première indexation (v33 ; pour les photos plus anciennes, date de leur dernière écriture). |

Index : `sha256`, `status`, et `path COLLATE NOCASE` (v32 : sous Windows et macOS, deux chemins qui ne diffèrent que par la casse sont le même fichier).

#### `metadata` : toutes les balises brutes

| Colonne | Rôle |
|---|---|
| `photo_id` | → `photos.id` (cascade), index. |
| `directory` | Groupe MetadataExtractor (« Exif IFD0 », « XMP », « GPS »…). |
| `tag`, `value` | Nom et valeur lisible de la balise. |

#### `lightroom_refs` : photo ↔ catalogue Lightroom

| Colonne | Rôle |
|---|---|
| `photo_id` | → `photos.id` (cascade). |
| `catalog_path` | Chemin du `.lrcat`. |
| `lr_file_id` | `AgLibraryFile.id_local` dans le catalogue. |
| `lr_path` | Chemin de la photo tel que Lightroom l'enregistre. |
| `match_kind` | 0 même chemin, 1 même nom + même date (± 2 s), 2 même nom seulement (v5). |

Clé primaire : (`photo_id`, `catalog_path`, `lr_file_id`).

#### `annotations` : réponses du chat validées par l'utilisateur (v2)

`id`, `photo_id` (cascade), `title` (intitulé choisi), `prompt` (question), `content` (réponse, éventuellement corrigée), `model`, `created_utc`.

#### Index plein texte FTS5

| Table virtuelle | Colonnes | Source |
|---|---|---|
| `photos_fts` | `description`, `path`, `elements` | `photos`, tenue à jour par les déclencheurs `photos_ai`, `photos_ad`, `photos_au`. |
| `annotations_fts` | `title`, `content` | `annotations`, déclencheurs `annotations_ai/ad/au`. |

Tokeniseur `unicode61 remove_diacritics 2` : les accents sont ignorés.

#### `exclusions` (v4)

`path` (PK, `COLLATE NOCASE`), `added_utc`. Fichiers retirés de l'index par l'utilisateur et ignorés par les indexations suivantes.

#### `embeddings` : recherche en langage naturel (v7, v8, v9)

| Colonne | Rôle |
|---|---|
| `photo_id` | PK, → `photos.id` (cascade). |
| `model` | Modèle d'embeddings (des vecteurs de modèles différents ne se comparent pas). |
| `text_hash` | Empreinte du modèle et du texte indexé : si elle change, le vecteur est recalculé. |
| `vector` | Vecteur du texte entier (description, éléments, réponses du chat). |
| `keywords_vector` | Vecteur de la ligne « Mots-clés » et des éléments (v8). |
| `subject_vector` | Vecteur du sujet principal (v9). |
| `updated_utc` | Date du calcul. |

#### `collections` : collections intelligentes (v12, v23)

`id`, `name` (unique, NOCASE), `query`, `natural` (recherche en langage naturel ou non), `precision` (cran du curseur), `created_utc`, `locations` (filtre « Emplacements » en JSON, v23), `tech_filter` (critères de la recherche avancée en JSON, v26).

#### `saved_queries` : requêtes du langage de filtres (v27)

`id`, `name` (unique, NOCASE), `query` (forme neutre, indépendante de la langue de l'interface), `created_utc`.

#### Personnes (v14)

| Table | Colonnes |
|---|---|
| `persons` | `id`, `name` (unique, NOCASE), `created_utc`. |
| `faces` | `id`, `photo_id` (cascade, index), `x`, `y`, `w`, `h` (cadre en fraction de l'image, 0 à 1), `confidence`, `embedding` (signature ArcFace de 512 `float32`), `crop` (vignette JPEG 128 px), `person_id` (→ `persons`, mis à NULL si la personne est supprimée, index), `ignored`. |
| `face_rejections` | (`face_id`, `person_id`) : « ce visage n'est pas cette personne », pour ne plus le proposer. |
| `face_groups` | `face_id` (PK), `root` : groupes de visages sans nom gardés entre deux ouvertures de la fenêtre Personnes, pour ne comparer que les nouveaux visages (v29). |
| `pending_faces` | `photo_id`, cadre `x`, `y`, `w`, `h`, `person`, `ignored` : noms et refus venus d'une sauvegarde du travail humain, réappliqués quand les visages de la photo seront détectés (v26). |

Aucun visage n'est nommé automatiquement : l'utilisateur confirme chaque nom.

#### Séries et projets (v17)

| Table | Colonnes |
|---|---|
| `series` | `id`, `name` (unique, NOCASE), `note`, `created_utc`. |
| `series_photos` | (`series_id`, `photo_id`) PK, `position` (ordre choisi). Index sur `photo_id`. |

#### Thésaurus de mots-clés (v18)

| Table | Colonnes |
|---|---|
| `keywords` | `id`, `name`, `parent_id` (→ `keywords`, arborescence), `pinned` (créé à la main), `created_utc`. Unicité du nom (NOCASE) par niveau. |
| `photo_keywords` | (`photo_id`, `keyword_id`, `source`) PK. `source` : 0 description de l'IA, 1 métadonnées IPTC/XMP du fichier, 2 catalogue Lightroom, 3 utilisateur. |
| `keyword_aliases` | `alias` (PK), `keyword_id` : renommages, fusions et rangements retenus pour les synchronisations suivantes ; `keyword_id` NULL = mot-clé écarté. |

Le thésaurus n'existe que dans la base : rien n'est écrit dans les fichiers ni dans Lightroom.

#### `publish_texts` : textes de publication (v19)

(`photo_id`, `kind`, `language`) PK, `text`, `model`, `updated_utc`. `kind` : `caption` (légende), `social` (réseaux sociaux), `alt` (texte alternatif, 250 caractères au plus). Un texte vide supprime la ligne.

#### `print_records` : tirages et ventes (v21)

`id`, `photo_id` (cascade, index), `kind` (0 tirage, 1 vente), `date`, `format`, `support`, `edition_no`, `edition_size`, `quantity`, `price`, `currency`, `client`, `place`, `note`, `created_utc`.

#### `description_translations` (v21)

(`photo_id`, `language`) PK, `text`, `source_hash` (empreinte de la description traduite : si elle change, la traduction est périmée), `model`, `user_edited` (corrigée à la main, jamais retraduite sans demande), `updated_utc`. La description d'origine n'est jamais modifiée.

#### `photo_tech` : valeurs techniques pour la recherche avancée (v26)

`photo_id` (PK, cascade), `make`, `lens`, `focal_mm`, `focal35_mm`, `aperture`, `iso`, `exposure_s`, `width`, `height`, `rating` (note XMP), `label` (étiquette de couleur XMP). Remplie depuis les métadonnées à l'indexation (et rattrapée pour les photos déjà en base lors de la migration).

#### `photo_nature` : nature de l'image (v30)

`photo_id` (PK, cascade), `nature` (0 inconnue, 1 photo, 2 illustration, 3 dessin, 4 capture d'écran, 5 document, 6 image IA), `confidence`, `source` (0 aucune, 1 métadonnées, 2 IA, 3 analyse de l'image, 4 utilisateur), `reason`, puis chaque indice séparément : `meta_nature`/`meta_confidence`/`meta_reason`, `look_nature`/`look_confidence`/`look_reason`, `ai_nature`/`ai_model` ; `user_edited`, `checked_utc`, `updated_utc`. Index sur `nature`.

#### Versions des analyses de l'IA (v28, v34)

| Table | Colonnes |
|---|---|
| `description_proposals` | `photo_id` (PK) : nouvelle description proposée par un autre modèle (`description`, `language`, `model`, `prompt`, `created_utc`), en attente de l'avis de l'utilisateur ; `old_description`, `old_model`, `old_described_utc` : ce qu'elle remplacerait. |
| `description_history` | `id`, `photo_id`, `description`, `language`, `model`, `prompt`, `described_utc`, `replaced_utc`, `batch` : anciennes descriptions gardées après un remplacement, pour revenir en arrière (par photo ou par lot). |
| `elements_history` | `id`, `photo_id`, `elements`, `model`, `prompt`, `elements_utc`, `edited`, `replaced_utc`, `batch` : anciens inventaires (v34). 5 versions au plus par photo. |

#### `trash` : corbeille (v26)

`id`, `photo_id`, `path`, `sha256`, `reason`, `deleted_utc` (index), `payload` (toute la fiche en JSON : description, inventaire, visages et noms, mots-clés, séries, ventes, textes…). Une photo retirée de l'index y reste `TrashRetentionDays` jours (30 par défaut) et peut être restaurée. Les fichiers eux-mêmes ne sont jamais touchés.

#### `damaged_files` (v31)

`path` (PK), `size_bytes`, `modified_utc`, `reason`, `checked_utc` : fichiers vides ou abîmés, signalés une fois puis ignorés tant que leur taille et leur date ne changent pas.

#### `model_timings` : performances des modèles (v25)

`id`, `server` (hôte:port, ou « PhotoDeepView » pour le modèle intégré), `model`, `task` (description, analyse détaillée…), `seconds`, `ok`, `at_utc`. Index (`model`, `server`, `task`). Alimente Fichier › Performances des modèles.

#### Sites web (v23, v24)

| Table | Colonnes |
|---|---|
| `web_sites` | `id`, `url` (unique), `host`, `cache_folder`, `page_limit` (200 par défaut), `pages_crawled`, `last_crawl_utc`, `created_utc`. |
| `web_images` | `photo_id` (PK, → `photos`, l'image téléchargée), `site_id` (→ `web_sites`, cascade, index), `image_url`, `page_url`, `alt_text`, `original_id` (→ `photos`, l'original dans la bibliothèque, mis à NULL si supprimé, index), `match_score`, `match_kind`, `fetched_utc`. |
| `web_image_pages` | (`photo_id`, `page_url`) : toutes les pages où l'image paraît. |
| `web_candidates` | (`photo_id`, `candidate_id`) PK, `score`, `ai_verdict` (1 oui, 0 non, NULL pas comparé), `ai_score` : jusqu'à 5 originaux possibles par image (v23, recréée si absente en v24). |

`match_kind` : 0 aucun, 1 même fichier, 2 même image (autre taille ou compression), 3 lien probable (avec pourcentage), 4 choisi à la main, 5 refusé par l'utilisateur, 6 confirmé par l'IA.

### 6.4 Requêtes utiles

```sql
-- Version et signature d'une base
PRAGMA user_version;          -- 34
PRAGMA application_id;        -- 1346651714 (0x50445642)

-- Photos décrites par modèle
SELECT description_model, count(*) FROM photos WHERE status = 2 GROUP BY 1;

-- Photos sans catalogue Lightroom
SELECT path FROM photos p WHERE NOT EXISTS (SELECT 1 FROM lightroom_refs r WHERE r.photo_id = p.id);

-- Recherche plein texte (accents ignorés)
SELECT p.path FROM photos_fts f JOIN photos p ON p.id = f.rowid WHERE photos_fts MATCH 'plage coucher';
```

Pour consulter une base, ouvrez une **copie** (ou la base application fermée) avec `sqlite3` ou DB Browser for SQLite. Les fonctions `pdv_fold` et `pdv_under` n'existent pas hors de l'application.

## 7. Migrations et sauvegardes

### 7.1 Historique du schéma

| Version | Logiciel | Changement |
|---|---|---|
| 1 | 0.1–0.2 | `photos`, `metadata`, `lightroom_refs`, `photos_fts` ; signature `application_id`. |
| 2 | 0.1–0.2 | `photos.user_edited` ; `annotations` et `annotations_fts`. |
| 3 | 0.1–0.2 | `photos.color_mode`. |
| 4 | 0.1–0.2 | `exclusions`. |
| 5 | 0.1–0.2 | `lightroom_refs.match_kind`. |
| 6 | 0.1–0.2 | `photos.description_prompt`, `described_utc`. |
| 7 | 0.1–0.2 | `embeddings`. |
| 8 | 0.1–0.2 | `embeddings.keywords_vector`. |
| 9 | 0.1–0.2 | `embeddings.subject_vector`. |
| 10 | 0.1–0.2 | `photos.elements*` ; `photos_fts` recréée avec la colonne `elements`. |
| 11 | 0.1–0.2 | `photos.elements_error`. |
| 12 | 0.3 | `collections`. |
| 13 | 0.4 | `photos.phash`, `sharpness`. |
| 14 | 0.5 | `persons`, `faces`, `face_rejections`, `photos.faces_utc`. |
| 15 | 0.6.1 | Empreintes visuelles effacées (nouvel algorithme dHash horizontal + vertical), recalculées. |
| 16 | 1.4 | `photos.visual_signature`. |
| 17 | 1.5 | `series`, `series_photos`. |
| 18 | 1.6 | `keywords`, `photo_keywords`, `keyword_aliases`. |
| 19 | 1.7 | `publish_texts`. |
| 20 | 1.8 | `photos.dominant_colors`. |
| 21 | 1.9 | `print_records`, `description_translations`. |
| 22 | 1.9.3 | `photos.elements_prompt`. |
| 23 | 2.0.0 | `collections.locations` ; `web_sites`, `web_images`, `web_candidates`, `web_image_pages`. |
| 24 | 2.0.1 | `web_candidates` recréée si absente (base passée en v23 avec une préversion). |
| 25 | 2.2.0 | `model_timings`. |
| 26 | 2.6.0 | `photo_tech` (rattrapée depuis les métadonnées), `trash`, `pending_faces` ; `photos.file_state`, `file_checked_utc`, `moved_to` ; `collections.tech_filter`. |
| 27 | 2.7.0 | `saved_queries`. |
| 28 | 2.8.0 | `description_proposals`, `description_history`. |
| 29 | 2.9.1 | `face_groups`. |
| 30 | 2.10.0 | `photo_nature`. |
| 31 | 2.10.8 | `damaged_files`. |
| 32 | 2.10.13 | Index `ix_photos_path_nocase`. |
| 33 | 2.11.1 | `photos.indexed_utc`. |
| 34 | 2.13.0 | `elements_history`. |

### 7.2 Fonctionnement

À l'ouverture, `PhotoDatabase.EnsureSchema` :

1. lit `user_version` ; refuse une base plus récente ou un fichier SQLite étranger ;
2. si la base existe déjà dans une version plus ancienne, **la copie** (`<base>.v<N>.bak`, API de sauvegarde SQLite, jamais écrasée) ;
3. applique dans **une seule transaction** toutes les étapes manquantes (`if (current < N)`), puis écrit la nouvelle version. Depuis la version 25, les étapes sont écrites pour pouvoir être rejouées sans erreur (`CREATE TABLE IF NOT EXISTS`, `AddColumnIfMissing`).

**Règle pour les développeurs :** une étape publiée ne doit plus jamais être modifiée, car des bases l'ont peut-être déjà appliquée. Toute correction passe par une nouvelle version (comme la 24, qui rattrape la 23). Une base mise à jour ne s'ouvre plus avec une version plus ancienne du logiciel. Ajouter une version : incrémenter `SchemaVersion`, ajouter le bloc `if (current < N)`, mettre à jour cette documentation et ajouter un test de migration.

### 7.3 Sauvegarde, transfert, fermeture

- **Archive `.pdvarchive`** (section 4.3) : à l'import, l'archive est extraite dans un fichier temporaire à côté de la destination, contrôlée (signature, empreintes SHA-256 valides, seuls déclencheurs connus, pas de vue), migrée si besoin, ses dossiers racine sont remplacés si l'utilisateur le demande (`PathRemapper` : photos, exclusions, catalogues Lightroom) ; une base existante est d'abord sauvegardée. Les chemins réseau `\\serveur\…` ne sont contactés qu'avec l'accord de l'utilisateur.
- **Copie cohérente** : `PhotoDatabase.BackupTo` utilise l'API de sauvegarde SQLite (journal WAL compris), sans modifier la base.
- **Fermeture** : surveillance coupée, tâche en cours annulée et attendue (20 s au plus), puis `PRAGMA wal_checkpoint(TRUNCATE)` sur la base PhotoDeepView : le fichier `.db` est alors complet à lui seul.

## 8. Indexation d'une photo

### 8.1 Une ou deux passes

Réglage `IndexingMode` (2.4) :

- **Passe rapide, puis l'IA** (par défaut) : toutes les photos sont d'abord indexées sans IA (métadonnées, empreinte, couleurs, nature, visages, lien Lightroom), sur plusieurs cœurs (`QuickPassThreads`, chaque travailleur avec sa connexion à la base). La passe IA décrit ensuite les photos qui attendent, dans l'ordre de la file de priorités (`DescriptionPriority` : dates, dossiers, disques branchés, note XMP, Lightroom, série, collection, personnes, mot-clé, appareil, format…), sinon dans l'ordre des dossiers de la liste.
- **Une seule passe** : chaque photo est indexée puis décrite avant la suivante.
- **Passe rapide seulement** : l'IA est lancée plus tard (Fichier › Décrire les photos sans description).

Avant tout traitement, `PhotoScanner` applique les `ScanRules` (dossiers de développement et de système, dossiers de logiciels, images de moins de 300 px sauf RAW) et les exclusions ; les fichiers vides ou abîmés (`DamagedFiles`) sont signalés une fois puis ignorés tant qu'ils ne changent pas.

### 8.2 Étapes pour une photo

`IndexingPipeline.ProcessAsync`, pour chaque fichier retenu :

```
1. Fiche existante, décrite, même taille et même date ?
     └─ oui : compléter ce qui manque (couleur, empreinte, visages), relier à Lightroom, fin.
2. SHA-256 du fichier.
3. Métadonnées (MetadataExtractor) : date, appareil, GPS, et toutes les balises.
4. Analyse couleur / noir et blanc / viré (sur l'ordinateur).
5. Fiche modifiée à la main ? → on garde la date, l'appareil, le GPS et la description de l'utilisateur.
6. Même SHA-256 déjà décrit ailleurs (copie, déplacement) ? → description recopiée, pas d'appel à l'IA.
7. Enregistrement (UpsertPhoto) et remplacement des métadonnées.
8. Pas encore décrite : image préparée → modèle vision → description (SetAiDescription, seulement si
   la fiche n'a pas été modifiée pendant la réponse) → analyse détaillée si demandée.
9. Empreinte visuelle, signature, couleurs dominantes (VisualFingerprinter) ; valeurs techniques
   (photo_tech) ; nature de l'image (métadonnées, analyse des pixels, ligne « NATURE: » du modèle).
10. Visages (FaceAnalyzer), si activé.
11. Lien Lightroom (LightroomIndex.Find) → lightroom_refs.
```

Après l'indexation, l'application calcule les embeddings manquants, synchronise les mots-clés et prépare les aperçus hors ligne.

### 8.3 Formats

| Catégorie | Extensions | Traitement |
|---|---|---|
| Directs | `.jpg`, `.jpeg`, `.png`, `.webp` | Simplement réduits. |
| À convertir | `.heic`, `.heif`, `.tif`, `.tiff` | Décodés par Magick.NET (libheif, libtiff). |
| RAW | `.dng`, `.cr2`, `.cr3`, `.nef`, `.arw`, `.raf`, `.orf`, `.rw2`, `.pef`, `.srw` | Plus grand aperçu JPEG intégré (`EmbeddedJpegExtractor`) ; à défaut (aperçu < 1000 px), développement par LibRaw via Magick.NET. |

### 8.4 Image envoyée au modèle

`MagickImagePreparer` : JPEG qualité 85, orientation EXIF appliquée, côté long réduit à `Vision.ImageMaxSide` (1536 px par défaut). La vignette n'est jamais envoyée au modèle.

### 8.5 Ce qui est calculé sans IA

| Calcul | Classe | Stockage |
|---|---|---|
| Couleur / noir et blanc / viré (chrominance Cb/Cr sur 256 px) | `ColorAnalyzer` | `photos.color_mode` |
| Empreinte dHash 64 bits et netteté | `VisualFingerprinter` | `photos.phash`, `sharpness` |
| Signature visuelle (couleurs, composition, lumière, contours) | `ImageSignature` | `photos.visual_signature` |
| Couleurs dominantes (k-moyennes en Lab, 6 au plus) | `DominantColors` | `photos.dominant_colors` |
| Visages : détection SCRFD (confiance ≥ 0,6, côté ≥ 36 px), signature ArcFace | `FaceAnalyzer` | `faces` |
| Nature de l'image d'après les métadonnées (appareil, type de source IPTC, C2PA, logiciel générateur, nom, taille d'écran) et les pixels (aplats, nuances) | `NatureFromMetadata`, `ImageLook` | `photo_nature` |

## 9. Modèle vision : Ollama et API compatible OpenAI

Trois types de « serveur » (`VisionProvider`) : **Ollama**, **compatible OpenAI** (LM Studio, llama.cpp, vLLM, LocalAI…) et **Embedded**, le modèle intégré. Celui-ci (`EmbeddedEngine`) fait tourner llama.cpp dans le processus par LLamaSharp : chargement à la première demande (mémoire libre vérifiée), contexte de 8192 jetons (16 384 au plus), image limitée à 2048 jetons avec carte graphique et 1024 sans, réponses JSON contraintes par une grammaire GBNF tirée du schéma (`JsonSchemaGrammar`), déchargement après 10 minutes d'inactivité. `CrashGuard` évite de recharger automatiquement un modèle dont le chargement a fait fermer l'application.

Pour les serveurs :

| | Ollama | Compatible OpenAI (LM Studio…) |
|---|---|---|
| Discussion | `POST /api/chat`, image en base64 dans `images`, `stream: false` | `POST /v1/chat/completions`, image en `data:image/jpeg;base64,…` dans un bloc `image_url`, `stream: false` |
| Options | `options.num_predict`, `temperature`, `repeat_penalty` ; `format` = schéma JSON | `max_tokens`, `temperature`, `repeat_penalty` ; `response_format` `json_schema` (renvoyé sans schéma si le serveur répond 400) |
| Liste des modèles | `GET /api/tags` | `GET /v1/models` (LM Studio 0.4+ : `GET /api/v1/models` pour les types) |
| Embeddings | `POST /api/embed` | `POST /v1/embeddings` |
| Clé d'API | — | `Authorization: Bearer <ApiKey>` |
| Chargement d'un modèle | automatique | LM Studio 0.4+ : `POST /api/v1/models/load` si le serveur répond « No models loaded » |

Utilisations du modèle :

| Fonction | Image envoyée | Classe |
|---|---|---|
| Description (3 à 5 phrases, « Sujet principal : », « Mots-clés : ») | oui | `PromptBuilder`, `IndexingPipeline`, `PhotoRedescriber` |
| Analyse détaillée (JSON par catégorie : personnes, corps, vêtements, animaux, objets, nature, lieu, véhicules, autres) | oui | `ContentAnalyzer` |
| Chat libre sur une photo (réponse enregistrée seulement si l'utilisateur valide) | oui, au premier message | `PhotoChatSession` |
| Interprétation de la recherche en critères JSON | non | `QueryInterpreter` |
| Relecture des résultats | non | `AiReranker` |
| Vérification visuelle des résultats | oui | `VisualReranker` |
| Traduction des descriptions | non | `DescriptionTranslator` |
| Textes de publication | non | `PublishingTextWriter` |
| Ordre d'exposition | non | `ExhibitionOrder` |
| Confirmation d'un original du web (deux images côte à côte, 768 px) | oui | `WebOriginalVerifier` |

Les réponses sont plafonnées à 64 Mo (`HttpClients.MaxResponseBytes`) ; les blocs `<think>` des modèles de raisonnement sont ignorés. La description se termine par une ligne « NATURE: … » (en anglais) qui est retirée du texte enregistré et devient un indice de `photo_nature`.

Clic droit › **Analyse par l'IA** (2.13, `AnalysisPlan`) : description et/ou contenu détaillé de photos choisies, avec le modèle de son choix, en refaisant tout ou seulement ce qui manque ou vient d'un autre modèle ; les versions remplacées vont dans `description_history` / `elements_history` (5 au plus) pour « Revenir à la version précédente ». **Comparer les descriptions entre modèles** (2.8) range les nouvelles descriptions dans `description_proposals` : rien n'est remplacé sans accord, et jamais par lot pour une fiche corrigée à la main.

## 10. Recherche

- **Recherche classique** : FTS5 sur `photos_fts` et `annotations_fts`, plus nom de fichier et chemin (`pdv_fold`), noms des personnes et mots-clés du thésaurus (descendants compris, par CTE récursive).
- **Langage de filtres** (2.7, `Search/Filters`) : une saisie qui commence par `?` est une requête précise, par exemple `? personne:Marie et note>=4 pas motclé:mariage`. Champs et opérateurs forment une liste fermée (`FilterVocabulary`), les types sont contrôlés, les valeurs passent en paramètres SQL ; les requêtes enregistrées (`saved_queries`) sont stockées sous une forme indépendante de la langue.
- **Recherche avancée** (2.6) : appareil, objectif, focale, ouverture, ISO, vitesse, dates, orientation, format, visages, état du fichier (`TechnicalFilter` sur `photo_tech`), combinable avec les autres recherches et enregistrable dans une collection (`tech_filter`).
- **Liste sans recherche** (2.11) : toute la base, chargée par pages (`PhotoDatabase.Browse`), dans l'ordre `ResultsOrder`.
- **Recherche en langage naturel** (`SemanticSearch`) : la phrase est nettoyée (« je cherche une photo de… »), interprétée en critères (`QueryPlan`, par l'IA ou par des règles), puis trois classements sont fusionnés (Reciprocal Rank Fusion) : similarité des embeddings (texte entier, mots-clés, sujet), mots-clés FTS5 (formes accordées, synonymes) et expressions exactes, plus l'inventaire des éléments. `CriteriaCheck` écarte les contradictions (« vêtue » pour « nue »). Options : relecture par l'IA, vérification visuelle. Curseur de précision à 5 crans.
- **Calcul des embeddings** : `EmbeddingIndexer`, par lots de 16, après chaque indexation et avant chaque recherche ; un vecteur est recalculé quand le texte ou le modèle change (`text_hash`).
- **Photos semblables et recherche par image** : comparaison des signatures visuelles en mémoire (force brute, quelques millisecondes pour des dizaines de milliers de photos).
- **Recherche par couleur** : distance ΔE entre les couleurs dominantes et la couleur choisie.
- **Filtre « Emplacements »** : condition SQL `pdv_under(path, racine)` sur les dossiers, disques et sites web choisis.

Les seuils et pondérations sont détaillés dans les [notes d'architecture](architecture.md), sections 5 bis à 5 ter.

## 11. Lightroom Classic

Un catalogue `.lrcat` est une base SQLite. `LightroomCatalogReader` l'ouvre **en lecture seule** :

```sql
SELECT f.id_local, r.absolutePath, fo.pathFromRoot, f.idx_filename, …
FROM AgLibraryFile f
JOIN AgLibraryFolder fo ON fo.id_local = f.folder
JOIN AgLibraryRootFolder r ON r.id_local = fo.rootFolder
```

- Chemin complet = `absolutePath` + `pathFromRoot` + `idx_filename`. Quand elles existent, la date (`Adobe_images.captureTime`) et l'appareil (`AgHarvestedExifMetadata`) servent à la correspondance par le nom.
- Mots-clés : `AgLibraryKeyword` / `AgLibraryKeywordImage`, avec leur hiérarchie.
- Catalogue verrouillé par Lightroom ouvert (`SQLITE_BUSY` / `SQLITE_LOCKED`) : copie temporaire du `.lrcat` (et de son `-wal`), lue puis supprimée.
- `LightroomIndex` charge tous les catalogues du dossier `LightroomFolder` en mémoire. Correspondance : chemin exact, sinon même nom + même date (± 2 s) + même appareil, sinon même nom seul.
- `PathNormalizer` : `/` partout, minuscules, Unicode en forme composée (macOS décompose parfois les accents), puis correspondances `LightroomPathMappings` (ex. `D:/Photos` ↔ `/Volumes/Photos`).

## 12. Autres modules

| Module | Fonctionnement |
|---|---|
| Doublons (`DuplicateFinder`) | Identiques : même SHA-256. Semblables : distance de Hamming des dHash ≤ 7. Rafales : même appareil, ≤ 3 s d'écart, distance ≤ 16. Rien n'est supprimé : « retirer de l'index » ajoute le chemin aux exclusions. |
| Personnes (`FaceClustering`) | Regroupement des visages sans nom (cosinus ≥ 0,45), suggestions vers une personne nommée (≥ 0,40), sauf refus enregistrés. |
| Séries (`SessionSuggester`) | Séances proposées : écart > 2 h ou > 3 km entre photos consécutives, 4 photos au moins. |
| Ordre d'exposition (`ExhibitionOrder`) | Par l'IA (récit, à partir des descriptions) ou par transitions visuelles (plus proche voisin sur la signature). |
| Disques externes (`VolumeInfo`, `FileChecker`) | Quatre états enregistrés dans `photos.file_state` : disponible, hors ligne (disque débranché : fiche, vignette et aperçu restent consultables), déplacée (à confirmer) ou introuvable. Fichiers déplacés retrouvés en trois étapes : nom + taille + date, puis date + image, puis contenu identique. |
| Emplacements des photos (`LocationMapping`) | Table « ancien dossier → nouveau dossier » (Mac ↔ Windows, autre disque) avec aperçu avant d'appliquer, pour les photos et les catalogues Lightroom. |
| Corbeille | Retirer une photo de l'index la place dans `trash` avec toute sa fiche, restaurable pendant 30 jours. |
| Travail humain (`HumanWork`) | Export JSON de tout ce que l'utilisateur a fait (photos reconnues par SHA-256), sauvegarde quotidienne automatique, réimport après une réindexation ou sur une autre base. |
| Nature des images (`Nature/`) | Classement photo / illustration / dessin / capture d'écran / document / image IA à partir de trois indices (métadonnées, pixels, modèle), corrigeable à la main. |
| Performances (`ModelBenchmark`, `ThroughputMeter`) | Vitesse en direct par serveur dans le bandeau ; test de vitesse et historique des durées (`model_timings`). |
| Noms des personnes (`NameSuggester`) | Auto-complétion, accents et casse ignorés. |
| Surveillance (`FolderWatcher`) | `FileSystemWatcher` par dossier ; lots signalés après 10 s de calme. Une photo supprimée hors du logiciel n'est jamais retirée de la base. |
| Exports | `ContactSheet` (QuestPDF, A4), `CsvExporter` (protection contre l'injection de formules), `HtmlExporter` (hors ligne, Content-Security-Policy stricte, valeurs échappées), `PhotoCopier` (jamais d'écrasement). |
| Statistiques, frise | Calculées en lecture seule (`PhotoDatabase.Statistics`, `TimelineBuilder`). |
| Mise à jour (`UpdateChecker`) | Une requête à `api.github.com/repos/grmic/PhotoDeepView/releases`, seulement sur demande (Aide › Rechercher une mise à jour). Rien n'est téléchargé ni installé. |

## 13. Indexation des sites web

Pour retrouver où une photo est publiée sur son propre site. Trois temps (`WebSiteIndexer`) :

1. **Lecture du site** (`WebCrawler`), comme un visiteur, sans JavaScript : `robots.txt` respecté (groupe « PhotoDeepView », sinon « * », RFC 9309), plans du site (`sitemap`, 20 au plus, sans DTD ni entité externe), puis liens des pages du même hôte (avec ou sans `www.`). Images retenues : `<img>` (avec `srcset` et chargement différé), `<picture>`, `og:image`, liens vers des images, `background-image`.
2. **Téléchargement** (`WebImageDownloader`) dans le cache `<base>-web/` : une fois par adresse, JPEG/PNG/WebP reconnus d'après leur contenu, images de moins de 400 px ignorées. Les images sont ensuite **indexées comme des photos** (description, empreinte…).
3. **Enregistrement et recherche de l'original** (`WebOriginalMatcher`), sans tenir compte des noms de fichiers : même fichier (SHA-256), même image (dHash ≤ 10 et signature ≥ 0,85), ou lien probable (probabilité ≥ 0,5, affichée en pourcentage) ; 5 candidats au plus (≥ 0,3). Les liens probables peuvent être confirmés par le modèle d'IA (`WebOriginalVerifier` : 3 candidats au plus, confiance ≥ 0,6). Les choix de l'utilisateur (`Manual`, `Rejected`) ne sont jamais remplacés.

Limites par défaut (`WebCrawlOptions`) : 200 pages (plafond 5000), 3000 images, pages ≤ 8 Mo, images ≤ 40 Mo, pause de 500 ms entre deux requêtes (ou le `Crawl-delay`, 10 s au plus). Les images qui ont disparu du site ne sont retirées qu'après une lecture complète.

Client HTTP (`WebHttp`) : User-Agent `PhotoDeepView/<version> (+https://github.com/grmic/photodeepview)`, 5 redirections au plus, pas de proxy, et **chaque connexion est vérifiée** : seules les adresses publiques d'Internet sont acceptées, sauf l'hôte du site donné par l'utilisateur. Une page ou une redirection ne peut donc pas faire contacter la box, le NAS ou l'ordinateur lui-même.

Retirer un site supprime ses images de la base (jamais les photos de la bibliothèque) et son cache (seulement les fichiers situés dans le dossier du cache, liens symboliques résolus).

## 14. Tâches de fond, priorités et parallélisme

- **Une tâche de fond à la fois** (indexation, analyse détaillée, nouvelle description, empreintes…), affichée dans un bandeau avec Pause et Arrêter. La pause attend la fin de la photo en cours. Un export peut tourner en même temps.
- **Serveur injoignable** (`ResilientVisionClient`, `ServerHealth`, 2.1) : la photo n'est pas comptée en erreur ; PhotoDeepView attend le retour du serveur à intervalles croissants, jusqu'à `ServerWaitMinutes` (30 min par défaut), puis le laisse de côté. Avec plusieurs serveurs, un serveur qui fonctionne reprend la photo d'un serveur en panne. Une erreur qui se reproduirait (modèle introuvable, clé refusée) n'est pas réessayée.
- **Pas de mise en veille** (`SleepInhibitor`) pendant une tâche : `caffeinate -i -m -s -w <pid>` sous macOS, `SetThreadExecutionState` sous Windows, `systemd-inhibit` sous Linux.
- **Reprise sur erreur** (`BatchRunner`) : délai dépassé, erreur HTTP ou base occupée → attente de 10 s, 30 s, 1 min, puis 2 min, trois essais au plus par photo, puis la photo est comptée en échec et la tâche continue. Seul l'arrêt demandé par l'utilisateur interrompt la tâche.
- **Priorité à l'utilisateur** (`ModelGate`) : la recherche et le chat passent avant les tâches de fond, qui attendent qu'aucune demande de l'utilisateur ne soit en cours avant d'envoyer la photo suivante.
- **Plusieurs serveurs d'IA** : un travailleur par serveur (principal + `ExtraVisionServers` activés), chacun avec sa propre connexion SQLite et son propre client ; les photos sont distribuées au fil de l'eau (`IndexingPipeline.RunParallelAsync`).
- **Écritures concurrentes** : l'IA n'écrit une description ou un inventaire que si le repère (`updated_utc`, `elements_updated`) n'a pas changé depuis la lecture ; une correction faite pendant la réponse du modèle l'emporte.

## 15. Réseau et confidentialité

| Destination | Quand | Données envoyées |
|---|---|---|
| Serveurs d'IA configurés (localhost ou réseau local) | Indexation, recherche, chat, tâches IA | Images réduites, descriptions, questions. |
| `api.github.com` | Seulement sur Aide › Rechercher une mise à jour | Une requête GET, User-Agent générique, aucune donnée personnelle. |
| Site web indiqué par l'utilisateur | Seulement à l'indexation d'un site | Requêtes de visiteur (pages, images). |
| `huggingface.co` (et ses serveurs de fichiers) | Seulement au téléchargement d'un modèle intégré demandé dans la fenêtre des modèles | Requêtes GET des fichiers du modèle. |

Aucune autre connexion : les visages sont analysés sur place, la télémétrie d'ONNX Runtime est coupée dès le démarrage (`OnnxTelemetry` : `ORT_DISABLE_TELEMETRY=1` dans l'environnement natif, plus `DisableTelemetryEvents` sous Windows), celle de Microsoft.Testing.Platform est retirée du projet de tests. Pour couper aussi la télémétrie des outils de compilation : `DOTNET_CLI_TELEMETRY_OPTOUT=1` et `AVALONIA_TELEMETRY_OPTOUT=1`.

Les échanges avec un serveur d'IA du réseau local se font en HTTP simple (non chiffré) : à réserver à un réseau de confiance.

## 16. Sécurité

Mesures en place (audit de la version 1.9, corrigé en 1.9.2) :

- **ImageMagick** (`MagickSecurity`, appliqué avant toute utilisation de Magick.NET) : seuls les formats de photo sont autorisés (un « .jpg » contenant du SVG, du PostScript ou du MSL est refusé), aucun programme externe, côté ≤ 60 000 px, 64 images au plus par fichier.
- **Base importée** (`PhotoDatabase.ImportChecks`) : signature vérifiée, empreintes SHA-256 de 64 caractères hexadécimaux (sinon un nom de vignette pourrait sortir du dossier), seuls les déclencheurs connus acceptés, aucune vue, `trusted_schema = OFF`, chemins réseau contactés seulement avec accord.
- **SQL** : requêtes paramétrées partout ; le langage de filtres est analysé puis vérifié (liste fermée de champs et d'opérateurs) avant de produire du SQL, les valeurs passant toujours en paramètres.
- **Archives à partager** : chiffrement AES-256-GCM authentifié par blocs (archive modifiée, tronquée ou réordonnée refusée), anonymisation optionnelle, aperçus réencodés sans métadonnées.
- **Modèles intégrés** : adresse figée sur une version précise du dépôt et empreinte SHA-256 vérifiée avant usage.
- **Réponses HTTP** plafonnées (64 Mo pour l'IA, 8 Mo par page et 40 Mo par image pour le web) ; manifeste d'archive ≤ 1 Mo ; vérification de l'espace disque libre avant une importation.
- **Web** : connexions limitées aux adresses publiques (protection contre la falsification de requêtes vers le réseau local), `robots.txt` respecté, XML lu sans DTD.
- **Exports** : HTML échappé avec une Content-Security-Policy qui interdit tout chargement externe ; CSV protégé contre les formules.
- **Ouverture de fichiers** : chemins passés en arguments, jamais à un shell (`FileLauncher`).
- **Publication** : actions GitHub épinglées par empreinte de commit, fichier `SHA256SUMS.txt` joint à chaque Release.

Limites connues : la clé d'API est enregistrée en clair dans `settings.json` ; le trafic vers un serveur d'IA du réseau local n'est pas chiffré ; un texte visible dans une photo peut influencer la réponse du modèle (injection de consigne) ; les applications ne sont pas signées par un certificat payant (signature ad hoc sur Mac, avertissement SmartScreen sous Windows).

## 17. Traduction de l'interface

- Textes des fenêtres : `src/PhotoDeepView.App/Resources/Strings.resx` (français, langue neutre) et `Strings.en.resx` (anglais, assemblage satellite `en/`).
- Messages du code (App et Core, exports compris) : `L.T("texte français")` et `L.F("… {0}", …)`, le texte français servant de clé ; traductions dans `src/PhotoDeepView.Core/Localization/English.cs`.
- `UiLanguage.Apply()` fixe la langue au démarrage à partir de `UiLanguage`.
- Les prompts, le lexique de recherche et les catégories d'éléments restent enregistrés en français dans la base ; les catégories sont traduites à l'affichage.
- Ajouter une langue : un fichier `Strings.xx.resx`, un dictionnaire comme `English.cs` et une entrée dans `AppSettings.AvailableUiLanguages`. `LocalizationTests` vérifie que chaque texte a sa traduction avec les mêmes paramètres `{n}`.

## 18. Compiler, tester, publier

### 18.1 Compiler et lancer

```bash
dotnet build
dotnet run --project src/PhotoDeepView.App
dotnet run --project src/PhotoDeepView.App -- --self-test rapport.txt   # vérifie les bibliothèques natives
```

`Directory.Build.targets` fixe le `RuntimeIdentifier` sur celui de la machine : `bin` ne contient que les bibliothèques natives d'une plateforme (environ 200 Mo au lieu de 1,3 Go). Voir aussi [Installer depuis le code source](installation.md).

### 18.2 Tests

```bash
dotnet test                                                     # toute la solution
dotnet test --project tests/PhotoDeepView.Core.Tests            # le projet de tests seul
dotnet test --project tests/PhotoDeepView.Core.Tests -- --filter-method "*Lightroom*"
```

- xUnit v3 avec Microsoft Testing Platform (déclaré dans `global.json`), plus de 600 tests (604 en 2.13.0, en comptant chaque cas des tests paramétrés) répartis en deux projets. **Interface** (`PhotoDeepView.App.Tests`, 2.11) : la vraie fenêtre principale sans écran (défilement jusqu'à la dernière photo, vignettes, ordre, liste pendant l'indexation), avec un dossier des données temporaire (`PHOTODEEPVIEW_DATA_FOLDER`). **Noyau** (`PhotoDeepView.Core.Tests`), y compris le modèle intégré avec un mini-modèle GGUF : scan, RAW, conversions, couleur, base et migrations, refus des fichiers étrangers, Lightroom (mini-catalogue), clients Ollama et OpenAI (serveur simulé), recherche (jeu d'évaluation en français), visages (images de scikit-image), doublons, exports, archives, sécurité, sites web (serveur simulé), traductions de l'interface.
- Les tests ne contactent aucun serveur extérieur ; un test vérifie que l'analyse des visages ne met aucun événement de télémétrie en file.
- Sous Windows, construire les chemins de test avec `Path.GetFullPath`.

### 18.3 Intégration continue (`.github/workflows/ci.yml`)

- Demande de fusion (pull request) : compilation et tests en Release sous **Windows** seulement (c'est ce qui décide de la fusion).
- Après fusion dans `main` : Windows et **macOS** ; le travail macOS ne bloque jamais (`continue-on-error`, files d'attente souvent longues).
- `concurrency` annule les exécutions périmées ; permissions en lecture seule.

### 18.4 Publication (`.github/workflows/release.yml`)

Déclenchée par une Release publiée sur github.com, une étiquette `v*` ou un lancement manuel :

1. **Windows** : `dotnet publish -r win-x64 --self-contained` en un seul fichier compressé → `PhotoDeepView-vX.Y.Z-Windows-x64.exe`, vérifié par `--self-test`.
2. **macOS** : `dotnet publish -r osx-arm64 --self-contained`, paquet `PhotoDeepView.app` (`packaging/macos/Info.plist`, icône `.icns`), signature ad hoc (`codesign --sign -`), vérifié par `--self-test`, zippé avec `ditto` → `PhotoDeepView-vX.Y.Z-macOS-AppleSilicon.zip`.
3. **Release** : `SHA256SUMS.txt`, notes tirées de `packaging/release-notes.md`. Une étiquette contenant « - » donne une préversion.

Changer de version : `<Version>` dans `Directory.Build.props` (affichée dans « À propos » et comparée par la recherche de mise à jour), puis `CHANGELOG.md`.

### 18.5 Captures d'écran de la documentation

`dotnet run --project tools/PhotoDeepView.Screenshots` crée une base de démonstration et refait les images de `docs/images` sans écran (Avalonia Headless) ; `PDV_LANG=en` pour les captures anglaises (`docs/images/en`).

## 19. Dépannage

| Symptôme | Cause probable | Que faire |
|---|---|---|
| « Ce fichier n'est pas une base PhotoDeepView » | Fichier SQLite d'un autre logiciel (catalogue Lightroom…) | Choisir un fichier `.db` de PhotoDeepView ou en créer un nouveau. Le fichier n'a pas été modifié. |
| Base refusée car plus récente | Base ouverte par une version plus récente | Mettre à jour PhotoDeepView. |
| « Le modèle n'a pas répondu à temps » | Modèle lent, image trop grande, serveur occupé | Augmenter `Vision.Timeout`, réduire `ImageMaxSide`, choisir un modèle plus léger. La photo sera reprise à la prochaine indexation. |
| « No models loaded » (LM Studio) | Chargement « juste à temps » désactivé | L'application demande le chargement elle-même (LM Studio 0.4+) ; sinon charger le modèle dans LM Studio. |
| Modèle d'embeddings refusé dans LM Studio | Version MLX vue comme un LLM | Utiliser la version GGUF (par exemple bge-m3). |
| Serveur du réseau injoignable | Le serveur n'écoute que localhost | Ollama : `OLLAMA_HOST=0.0.0.0` ; LM Studio : activer « Serve on Local Network ». |
| Pas de lien Lightroom | Chemins différents (autre système, autre disque) | Renseigner `LightroomPathMappings` (Paramètres › Lightroom). |
| Visages non détectés | Modèles ONNX absents (`bin/onnx`) | `PhotoDeepView --self-test` indique ce qui manque. |
| Erreur inattendue | — | Aide › Journal des erreurs, ou `logs/` dans le dossier des données. |
| Le modèle intégré refuse de se charger | Mémoire insuffisante, ou plantage précédent (`modele-en-chargement.txt`) | Choisir un modèle plus petit dans Fichier › Modèles d'IA intégrés ; la fenêtre indique ce qui tient en mémoire. |
| Réglages revenus aux valeurs par défaut | `settings.json` illisible | Récupérer ce qui sert dans `settings.json.illisible-…`. |
| Base après migration ratée | — | La copie `<base>.v<N>.bak` à côté de la base est l'état d'avant : fermer l'application, la renommer en `.db`. |
