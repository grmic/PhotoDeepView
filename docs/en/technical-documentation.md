# PhotoDeepView: technical documentation

_Version 2.13.0, database schema 34, December 2026. Written from the source code of the `main` branch._

This document describes the internals of PhotoDeepView: architecture, processing, dependencies, configuration files, data model, build, tests, release and security. It is intended for developers and advanced users. To learn how to use the software, see the [user guide](user-guide.md). The details of the algorithms (search thresholds, visual signatures, face grouping, etc.) are in the [design notes (French)](../architecture.md).

## Table of contents

1. [Overview](#1-overview)
2. [Code organization](#2-code-organization)
3. [Dependencies](#3-dependencies)
4. [Application files and folders](#4-application-files-and-folders)
5. [Settings: settings.json](#5-settings-settingsjson)
6. [Data model](#6-data-model)
7. [Migrations and backups](#7-migrations-and-backups)
8. [Indexing a photo](#8-indexing-a-photo)
9. [Vision model: Ollama and OpenAI-compatible API](#9-vision-model-ollama-and-openai-compatible-api)
10. [Search](#10-search)
11. [Lightroom Classic](#11-lightroom-classic)
12. [Other modules](#12-other-modules)
13. [Website indexing](#13-website-indexing)
14. [Background tasks, priorities and parallelism](#14-background-tasks-priorities-and-parallelism)
15. [Network and privacy](#15-network-and-privacy)
16. [Security](#16-security)
17. [Interface translation](#17-interface-translation)
18. [Build, test, release](#18-build-test-release)
19. [Troubleshooting](#19-troubleshooting)

---

## 1. Overview

PhotoDeepView is a desktop application (macOS on Apple silicon, Windows 10/11; Linux builds but is not tracked) that:

1. scans one or more photo folders (JPEG, PNG, WebP, HEIC, TIFF, RAW);
2. reads all the metadata (EXIF, IPTC, XMP, GPS, etc.);
3. has each image described by a **vision model**: built into the application (llama.cpp via LLamaSharp, since 2.12), or served by Ollama, LM Studio or any OpenAI-compatible API, on the computer or the local network;
4. computes on the computer, without AI: color or black and white, visual fingerprint, visual signature, dominant colors, faces, kind of image (photo, illustration, screenshot, AI image, etc.);
5. finds the **Lightroom Classic catalogs** (`.lrcat`) that reference the photo;
6. stores everything in **a single SQLite database**, which can be queried with free text (FTS5) or natural language (embeddings).

Principles that guide all the code:

- **Photos are never modified.** Neither the files, nor their metadata, nor the Lightroom catalogs (opened read-only). The software never deletes any photo file.
- **Nothing goes out to the Internet.** Images only go to the AI servers chosen by the user. The only exceptions, all triggered by the user: the update check (GitHub), the download of a built-in model (Hugging Face) and the indexing of a website.
- **Human work never depends on the AI.** A record edited by hand is never overwritten by a reindexing or by an AI response that arrives in the meantime; everything the user has done themselves (names, corrections, series, keywords, sales, etc.) is backed up every day in a separate JSON file and can be reapplied.
- **Can be resumed at any time.** Each photo is saved as soon as it is processed; stopping only loses the photo in progress.

```
            ┌──────────────── PhotoDeepView.App (Avalonia, MVVM) ────────────────┐
            │  Windows, ViewModels, thumbnails, task banner, settings             │
            └───────────────────────────────┬────────────────────────────────────┘
                                            │ calls
            ┌───────────────────────────────▼────────────────────────────────────┐
            │                PhotoDeepView.Core (no dependency on the UI)         │
            │  Scanning · Metadata · Imaging · Vision · Search · Faces · Lightroom │
            │  Duplicates · Similarity · Keywords · Series · Export · Web · Backup │
            │  Embedded (llama.cpp) · Nature · Comparison · Diagnostics            │
            │                         Storage (PhotoDatabase)                      │
            └──────┬──────────────┬──────────────┬───────────────┬───────────────┘
                   │              │              │               │
             SQLite database  AI: built-in    Lightroom       Photo files
             (.db, WAL)       model or        catalogs        (read-only)
                              servers (Ollama, (read-only)
                              LM Studio…)
```

## 2. Code organization

```
PhotoDeepView.slnx                Solution (.slnx format)
Directory.Build.props             Version (2.13.0), net10.0, Nullable, warnings = errors
Directory.Build.targets           RuntimeIdentifier = that of the building machine
global.json                       SDK 10.0.100 (rollForward latestFeature), MTP test runner
src/
  PhotoDeepView.Core/             All the logic, no user interface
  PhotoDeepView.App/              Avalonia interface ("PhotoDeepView" executable)
tests/
  PhotoDeepView.Core.Tests/       xUnit v3 tests of the core (test images and mini GGUF model in Assets/)
  PhotoDeepView.App.Tests/        Interface tests: the real main window, without a display (Avalonia Headless)
tools/
  PhotoDeepView.Screenshots/      Regenerates the documentation screenshots (Avalonia Headless)
packaging/
  macos/Info.plist, .icns         .app bundle
  icon/                           Icon (© Micg, not under the MIT license) and make-icons.py script
  release-notes.md                Release notes template
.github/workflows/                ci.yml (tests), release.yml (published releases)
docs/                             Documentation in French; docs/en in English
```

### 2.1 Core: `src/PhotoDeepView.Core`

| Folder | Role |
|---|---|
| `IndexingPipeline.cs` | Chain of steps for each photo (section 8). |
| `DamagedFiles.cs` | Empty or damaged files (beginning filled with zeros), reported once then ignored as long as they do not change. |
| `PauseController.cs`, `PhotoRedescriber.cs` | Pause between two photos; "Re-describe with the current prompt". |
| `Scanning/` | `PhotoScanner` (scanning, several folders, deduplication), `SupportedFormats`, `FolderWatcher` (watching), `ScanRules` (software and system folders, small images ignored). |
| `Hashing/` | `FileHasher`: SHA-256 of the file. |
| `Metadata/` | `PhotoMetadataReader` (MetadataExtractor), `MetadataQuery` (table sorting and filtering). |
| `Imaging/` | `MagickImagePreparer` (image sent to the model), `EmbeddedJpegExtractor` (RAW preview), `ThumbnailCache`, `ColorAnalyzer`, `MagickSecurity`. |
| `ColorAnalysis/` | `DominantColors` (k-means in Lab) and color search. |
| `Vision/` | `OllamaVisionClient` and `OpenAiCompatibleVisionClient` clients, `ResilientVisionClient` and `ServerHealth` (reconnection, waiting for an unreachable server), `PromptBuilder`, `PhotoChatSession`, `VisionServerProbe`, `VisionClientFactory`, `VisionSettings`. |
| `Embedded/` | Built-in model (2.12): `EmbeddedEngine` (llama.cpp via LLamaSharp), `EmbeddedModelCatalog` (offered models, pinned addresses and fingerprints), `EmbeddedModelManager` and `ModelDownloader` (download on demand, resume, SHA-256 check), `EmbeddedModelAdvisor` and `MachineInfo` (advice based on memory and graphics card), `JsonSchemaGrammar` (JSON schema → GBNF grammar), `NativeRuntime` (Metal, Vulkan or processor), `CrashGuard`. |
| `Nature/` | Kind of image (2.10): `NatureFromMetadata` (EXIF, IPTC, C2PA, software, name, format), `ImageLook` (pixel analysis), `NatureAnswer` ("NATURE:" line added by the model). |
| `Comparison/` | `DescriptionProposer` (new description proposed by another model, to be compared), `WordDiff` (word-by-word comparison). |
| `Content/` | `ContentAnalyzer` (detailed analysis: JSON inventory of visible elements), `PhotoElements`. |
| `Search/` | Embeddings (`EmbeddingClient`, `EmbeddingIndexer`, `EmbeddingServerProbe`, `LmStudioLoader`), `SemanticSearch`, `SemanticText`, `QueryPlan`/`QueryInterpreter`, `CriteriaCheck`, `AiReranker`, `VisualReranker`, French lexicon; `Filters/` (`?` filter language, 2.7), `TechnicalFilter`/`TechnicalInfo` (advanced search: lens, focal length, ISO, etc.). |
| `Faces/` | `FaceAnalyzer` (SCRFD + ArcFace via FaceAiSharp), `FaceClustering`, `PersonQuery`, `OnnxTelemetry`. |
| `Duplicates/` | `VisualFingerprint` (64-bit dHash + sharpness), `DuplicateFinder`. |
| `Similarity/` | `ImageSignature` (159 values), `SimilarPhotoFinder` (similar photos, search by image). |
| `Lightroom/` | `LightroomCatalogReader`, `LightroomIndex`, `PathNormalizer`. |
| `Keywords/` | `KeywordParser` ("Keywords" line of the descriptions, IPTC/XMP keywords). |
| `Series/` | `SessionSuggester` (sessions), `ExhibitionOrder` (hanging order). |
| `Publishing/` | Publication texts: caption, social networks, alternative text. |
| `Translation/` | `DescriptionTranslator` (translation of descriptions, text only). |
| `Sales/` | Prints and sales, limited edition control. |
| `Timeline/` | `TimelineBuilder` (years / months / days timeline). |
| `Files/` | `VolumeInfo` (external drives), `FileChecker` (online, offline, not found, moved files). |
| `Locations/` | "Locations" filter (folders, drives, websites). |
| `Web/` | Website indexing (section 13). |
| `Export/` | PDF contact sheet, CSV, HTML mini-site, file copy. |
| `Backup/` | `.pdvarchive` archive (`DatabaseArchive`, `ArchiveCrypto` encryption, anonymization), `PathRemapper` and `LocationMapping` (Mac ↔ Windows paths, other drive), `HumanWork` and `HumanWorkBackup` (human work as JSON). |
| `Background/` | `BatchRunner` (photo-by-photo tasks with retry), `ModelGate` (user priority), `DescriptionPriority` (description priority queue), `AnalysisPlan` (right-click › AI analysis), `ModelBenchmark` and `ThroughputMeter` (server speed). |
| `Diagnostics/` | `ErrorLog` (daily error log), `ErrorText` (short cause displayed). |
| `Updates/` | `UpdateChecker` (GitHub Releases, on demand). |
| `Settings/` | `AppSettings`, `SettingsStore`. |
| `Storage/` | `PhotoDatabase`, a partial class split by topic: `.Browse`, `.Filter`, `.Tech`, `.Keywords`, `.Series`, `.Web`, `.Prints`, `.Publishing`, `.Translations`, `.Nature`, `.Proposals`, `.Versions`, `.HumanWork`, `.Trash`, `.FileStates`, `.Damaged`, `.Priority`, `.QuickPass`, `.SavedQueries`, `.Timings`, `.Statistics`, `.Transfer`, `.Anonymize`, `.ImportChecks`. |
| `Localization/` | `L.T` / `L.F` and the `English.cs` dictionary. |
| `Platform/` | `HttpClients` (capped HTTP clients), `FileLauncher` (open, show in Finder / Explorer), `SleepInhibitor` (no sleep mode during a task). |
| `Models/` | `PhotoRecord`, `Annotation`, `LightroomReference`, `MetadataEntry`, `SmartCollection`. |

### 2.2 Interface: `src/PhotoDeepView.App`

- **MVVM** with CommunityToolkit.Mvvm (`[ObservableProperty]`, `[RelayCommand]`). `MainViewModel` is split into partial files by topic (`.Browse`, `.Filters`, `.Advanced`, `.QuickPass`, `.Priority`, `.Analysis`, `.Compare`, `.Embedded`, `.HumanWork`, `.Nature`, `.Monitoring`, `.Reliability`, `.Share`, `.Mapping`, `.Web`, `.Locations`, `.Similar`, `.Series`, `.Sales`, `.Publishing`, `.Colors`, `.Files`).
- **Windows** (`Views/`): main, settings, record, chat, duplicates, people, export, viewer, statistics, series, keywords, file check, timeline, color search, publication texts, exhibition order, prints, sales, translation, websites, archive import and sharing, advanced search, filter language help, AI priorities, AI analysis, description comparison, model performance, built-in models, human work, trash, photo locations, update, about. The most recent ones are written in C# only (no `.axaml`).
- `Controls/VirtualizingWrapPanel`: virtualized thumbnail grid (only the visible rows have a control).
- `Resources/Strings.resx` (French, neutral language) and `Strings.en.resx`: interface texts.
- `Program.Main` first applies the ImageMagick security rules, turns off ONNX Runtime telemetry, then handles `--self-test` or starts the interface.
- `SelfTest.cs`: `PhotoDeepView --self-test [file]` checks that Magick.NET, SQLite, QuestPDF and the ONNX face models load (used by the release pipeline).
- `Errors.cs`: an unexpected error is written to the log (`logs/` in the data folder) instead of closing the application; Help › Error log displays it.

## 3. Dependencies

### 3.1 Environment

| Item | Version | Note |
|---|---|---|
| .NET SDK | 10.0.100 or newer (10.0.x) | Pinned by `global.json` (`rollForward: latestFeature`). .NET 10 is an LTS release. |
| Language | C# `latest` | `Nullable` enabled, `TreatWarningsAsErrors`. |
| Systems | macOS 14+ (arm64), Windows 10/11 (x64) | Native binaries provided by the NuGet packages. |

### 3.2 NuGet packages

| Package | Version | Project | Usage | License |
|---|---|---|---|---|
| Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent2, Avalonia.Fonts.Inter | 12.2.1 | App | Cross-platform interface, Fluent 2 theme, Inter font | MIT (font: OFL 1.1) |
| AvaloniaUI.DiagnosticsSupport | 2.2.3 | App | Development tools, Debug only | MIT |
| CommunityToolkit.Mvvm | 8.4.2 | App | MVVM (code generators) | MIT |
| Microsoft.Data.Sqlite | 10.0.16 | Core | SQLite with FTS5 (SQLite provided by SQLitePCLRaw) | MIT |
| MetadataExtractor | 2.10.0 | Core | EXIF, IPTC, XMP, GPS, ICC, maker notes | Apache 2.0 |
| Magick.NET-Q8-AnyCPU | 15.1.2 | Core | HEIC, TIFF, RAW decoding (LibRaw), resizing, JPEG | Apache 2.0 / ImageMagick license |
| FaceAiSharp.Bundle | 0.6.38 | Core | Face detection (SCRFD) and signature (ArcFace), models included | MIT; InsightFace models: non-commercial use |
| Microsoft.ML.OnnxRuntime | 1.32.0 | Core | Running the face models | MIT |
| AngleSharp | 1.11.1 | Core | HTML parsing of websites (no JavaScript) | MIT |
| LLamaSharp, LLamaSharp.Backend.Cpu | 1.1.2 | Core | Built-in model: llama.cpp (the Cpu package also contains Metal for Apple Silicon Macs) | MIT |
| LLamaSharp.Backend.Vulkan.Windows | 1.1.2 | Core | Graphics card on Windows (NVIDIA, AMD, Intel), only for `win-x64` | MIT |
| QuestPDF | 2026.9.2 | Core | PDF contact sheet | Community license (free for individuals, open source and companies with less than one million dollars in revenue) |
| xunit.v3 / xunit.runner.visualstudio | 4.0.4 / 4.0.2 | Tests | Unit tests (Microsoft Testing Platform) | Apache 2.0 |
| Avalonia.Headless, Avalonia.Skia | 12.2.1 | Screenshots, interface tests | Screenshots without a display | MIT |

The list of licenses is maintained in [THIRD-PARTY-NOTICES.md](../../THIRD-PARTY-NOTICES.md). To update a package: change its version in the `.csproj`, build, run the tests, then check `--self-test` on a published build (native libraries often change).

### 3.3 AI models

| Need | Server | Calls | Example models |
|---|---|---|---|
| Everything below, without any other software | **Built-in model** (2.12), downloaded on demand from Hugging Face into `modeles/` | direct calls to llama.cpp | Qwen3-VL 2B, 4B or 8B Instruct (GGUF Q4_K_M + mmproj Q8_0 projector) for photos; bge-m3 Q8_0 (GPUStack) for search |
| Description, chat, detailed analysis, search interpretation, re-reading, translation, publication texts | **Ollama** (port 11434) or **OpenAI-compatible** server: LM Studio (port 1234), llama.cpp, vLLM, LocalAI | see section 9 | vision model: `qwen2.5vl:7b` (default value), Qwen3-VL, Gemma 3… |
| Natural language search | same server or another one | `POST /api/embed` (Ollama), `POST /v1/embeddings` | preferably multilingual: bge-m3 (GGUF version in LM Studio), nomic, e5 |

Ollama or LM Studio models are installed by the user in those applications, under their own license. Built-in models are only downloaded on request (File › Built-in AI models…, offered once at first launch): address pinned to a revision identifier of the Hugging Face repository and SHA-256 fingerprint checked, resume of an interrupted download. The engine checks free memory before loading and releases the model after 10 minutes without use; it uses Metal on Apple Silicon Macs, Vulkan on Windows if the card allows it, otherwise the processor (very slow). The only models shipped with the application are the face models (SCRFD and ArcFace, in the NuGet packages, copied to `bin/onnx`).

## 4. Application files and folders

### 4.1 Data folder

The data folder is `Environment.SpecialFolder.LocalApplicationData` + `PhotoDeepView` (`SettingsStore.DefaultDataFolder`). The `PHOTODEEPVIEW_DATA_FOLDER` environment variable replaces it (used by the interface tests so that the real database is never touched).

| System | Path |
|---|---|
| macOS | `~/Library/Application Support/PhotoDeepView/` |
| Windows | `%LOCALAPPDATA%\PhotoDeepView\` (usually `C:\Users\<name>\AppData\Local\PhotoDeepView\`) |
| Linux | `~/.local/share/PhotoDeepView/` |

Contents:

| File or folder | Role | Can it be deleted? |
|---|---|---|
| `settings.json` | Settings (section 5). Written to `settings.json.tmp` then renamed. | Yes: the default settings come back. |
| `settings.json.illisible-AAAAMMJJ-HHMMSS` | Unreadable settings file set aside instead of being overwritten. | Yes, after recovering whatever is useful. |
| `photodeepview.db` | Default database, if the user has not chosen another one. | No (it is the index). |
| `photodeepview.db-wal`, `-shm` | SQLite journal (WAL mode), emptied on close. | Not while the application is running. |
| `thumbnails/<sha256>-192.jpg`, `-512.jpg` | List and grid thumbnails, named after the file fingerprint (a moved photo keeps its thumbnail). | Yes: they are recreated. |
| `previews/<sha256>-1600.jpg` | Previews of photos on external drives, to view them with the drive unplugged (`OfflinePreviews` setting). | Yes, but offline photos will no longer have a preview. |
| `logs/photodeepview-AAAA-MM-JJ.log` | Error log, one file per day (10 MB at most), kept 14 days. | Yes. |
| `modeles/<id>/*.gguf` | Downloaded built-in models (`EmbeddedModelsFolder` setting for another folder). Several GB. | Yes, from the built-in models window. |
| `modele-en-chargement.txt` | Present only while a built-in model is loading: if left behind after a crash, it prevents the same model from being reloaded automatically. | Yes. |

### 4.2 Next to each database

A database can be placed anywhere (File › New database / Open database). Next to it:

| File | Role |
|---|---|
| `<base>.db-wal`, `<base>.db-shm` | SQLite journal. |
| `<base>.db.v<N>.bak` (or `.v<N>-<n>.bak`) | Full copy made before moving the database from schema N to the current schema. Never overwritten. |
| `<base>-web/<site>/<16 hex>/<nom>.<ext>` | Cache of the images of the indexed websites (section 13). The `<site>` folder is the host (and the port, and the starting path if there is one). |
| `<base>-travail-humain/travail-humain-*.json` | Automatic backup of human work (`HumanWorkAutoBackup` setting), one file per day if it has changed, 30 days kept. Configurable folder (`HumanWorkBackupFolder`). |

Avoid placing the database in a synchronized folder (kDrive, Dropbox, iCloud, OneDrive): synchronizing an open SQLite file with its WAL journal can corrupt it.

### 4.3 Files produced on demand

- **Archive** `.pdvarchive` (File › Back up / transfer): a zip containing `PhotoDeepView.db` (consistent copy made with the SQLite backup API) and `manifest.json` (`format`, `appVersion`, `schema`, `createdUtc`, `platform`, `databaseName`, `photos`, `roots`: root folders and number of photos). The photos are not in the archive. Archive to share (2.9): prepared from a copy, with optional anonymization (names of people replaced, paths shortened), previews of 512 to 1600 px without metadata, and password encryption (AES-256-GCM, PBKDF2-HMAC-SHA256 key with 600,000 iterations, authenticated 1 MiB blocks).
- **Human work** (File › Human work): export and re-import of the JSON file, each photo recognized by its SHA-256 rather than by its path.
- **Exports**: PDF (contact sheet, also for File › Print), CSV (`;` or `,` depending on regional settings, UTF-8 with BOM), HTML mini-site (`index.html`, `photos/NNNN.html`, `vignettes/`, `images/`), file copy (never overwrites; `.xmp` and `.aae` optional).
- Temporary file `pdv-lrcat-copy-*` in the system temporary folder, when an open Lightroom catalog must be copied to be read (deleted immediately).

## 5. Settings: settings.json

The settings are a C# `record` (`Core/Settings/AppSettings.cs`) serialized by `System.Text.Json` (indented, enumerations as text). A missing key takes its default value; an unreadable file is set aside (`settings.json.illisible-…`) and the default settings come back. The file can be edited by hand, with the application closed.

### 5.1 Main keys

| Key | Type | Default | Role |
|---|---|---|---|
| `Vision` | object | see 5.2 | Main AI model (built-in or server), language, prompts. |
| `EmbeddedModelsFolder` | text | `""` | Folder of the built-in models; empty = `modeles/` in the data folder. |
| `EmbeddedModelProposed` | boolean | `false` | The offer to install a built-in model has already been made. |
| `ExtraVisionServers` | list | `[]` | Additional AI servers for background tasks (`Provider`, `Endpoint`, `Model`, `ApiKey`, `Enabled`). Language, prompts and image size are taken from the main server. |
| `Embedding` | object | see 5.3 | Embedding model for natural language search. |
| `UiLanguage` | text | `""` | `fr`, `en`, or empty for the system language (fr* → French, otherwise English). |
| `DatabasePath` | text | `""` | Open database; empty = `photodeepview.db` in the data folder. |
| `RecentDatabases` | list | `[]` | Recent databases (8 at most). |
| `PhotoFolders` | list | `[]` | Folders to index: `{ "Path": "...", "IncludeSubfolders": true }`. |
| `PhotoFolder`, `IncludeSubfolders` | text, boolean | `""`, `true` | Old single-folder setting, used if `PhotoFolders` is empty. |
| `WatchFolders` | boolean | `false` | Watch the folders and index added or modified photos. |
| `DescribeWithAi` | boolean | `true` | Have the photos described during indexing. |
| `IndexingMode` | enumeration | `QuickThenAi` | `OnePass` (each photo described before the next one), `QuickThenAi` (quick pass without AI over everything, then the AI), `QuickOnly` (the AI later). |
| `QuickPassThreads` | integer | `0` | Photos processed at the same time without AI; 0 = half the cores. |
| `ExcludedFolderNames` | list | node_modules, .git, Program Files, AppData… | Folders ignored by indexing (name only, case ignored). |
| `SkipSoftwareFolders` | boolean | `true` | Ignore folders that contain a program (.exe, .dll, etc.) and .app bundles. |
| `MinImageSide` | integer | `300` | Smaller images ignored (long side, px; 0 = no limit; never RAW files). |
| `DescriptionPriority`, `DescriptionPriorityEnabled`, `PriorityPresets` | object, boolean, list | empty queue, `true`, `[]` | Priority queue of the AI description and saved queues. |
| `PreventSleepDuringTasks` | boolean | `true` | Prevent sleep mode during a task. |
| `ServerWaitMinutes` | integer | `30` | Maximum wait for an unreachable AI server before setting it aside (1 min to 24 h). |
| `HumanWorkAutoBackup`, `HumanWorkBackupFolder` | boolean, text | `true`, `""` | Daily backup of human work; empty folder = next to the database. |
| `TrashRetentionDays` | integer | `30` | Days in the trash before the record is permanently erased (1 to 365). |
| `LocationMappings` | list | `[]` | Folder mappings already used (old → new). |
| `NatureAnalysisDeclined` | boolean | `false` | Stop offering the analysis of the kind of photos at startup. |
| `AnalyzeContentDuringIndexing` | boolean | `false` | Detailed analysis (inventory of elements) during indexing. |
| `DetectFacesDuringIndexing` | boolean | `true` | Look for faces during indexing. |
| `OfflinePreviews` | boolean | `true` | Keep a 1600 px preview of photos on external drives. |
| `LightroomFolder` | text | `""` | Folder where to look for `.lrcat` files (subfolders included). |
| `LightroomPathMappings` | dictionary | `{}` | Path mappings between systems, e.g. `"D:\\Photos": "/Volumes/Photos"`. |
| `NaturalLanguageSearch` | boolean | `true` | Interpret the input as a sentence. |
| `InterpretQueryWithAi` | boolean | `true` | The model turns the request into criteria (falls back to rules). |
| `RerankWithAi` | boolean | `false` | Re-reading of the best results by the model (text). |
| `RerankVisually` | boolean | `false` | Checking of the best results by the vision model (image). |
| `SearchPrecision` | enumeration | `Balanced` | Notch of the precision slider. |
| `ShowThumbnails`, `ThumbnailSize` | boolean, integer | `true`, `64` | Thumbnails in list mode. |
| `ResultsAsGrid`, `GridThumbnailSize` | boolean, integer | `false`, `160` | Grid mode and zoom. |
| `ResultsOrder` | enumeration | `TakenDesc` | Order of the list: date taken, folder or indexing date. |
| `FreezeResultsDuringIndexing` | boolean | `false` | "Freeze view" during indexing. |
| `TaskBannerCollapsed`, `PhotoFoldersCollapsed` | boolean | `false` | Task banner and folder area collapsed. |
| `SlideshowSeconds` | integer | `5` | Slideshow duration (2 to 60 s). |
| `ExportFields` | list | `[]` | Attributes of the exports, in order (keys of `ExportFields`); empty = default choice. |
| `ContactSheetLongText` | integer | `2` | Long texts of the contact sheet: 1 = the beginning, 2 = in full. |
| `PublishInstructions`, `PublishLanguage` | text | `""` | Instructions and language of the publication texts. |
| `ExhibitionInstructions` | text | `""` | Instructions for the exhibition order. |
| `VerifyWebOriginalsWithAi` | boolean | `true` | Have the AI confirm probable links between a web image and its original. |

### 5.2 `Vision`

| Key | Default | Role |
|---|---|---|
| `Provider` | `Ollama` | `Ollama`, `OpenAiCompatible` or `Embedded` (built-in model; `Model` is then its identifier, for example `qwen3-vl-4b`). |
| `Endpoint` | `http://localhost:11434` | Server address (local or local network). |
| `Model` | `qwen2.5vl:7b` | Model name as the server lists it. |
| `Language` | `fr` | Language of the descriptions (BCP 47 code). |
| `DescriptionPrompt`, `ChatPrompt`, `ElementsPrompt` | `null` | Custom prompts (Settings › Prompts); `null` = default prompt. The program always adds what it needs (the "Keywords" line, framing, JSON format, "off-topic" rule). |
| `ApiKey` | `null` | API key, sent as `Authorization: Bearer` to OpenAI-compatible servers. |
| `ImageMaxSide` | `1536` | Long side of the image sent to the model, clamped from 512 to 4096. |
| `Timeout` | `00:03:00` | Maximum delay for a response. |

### 5.3 `Embedding`

| Key | Default | Role |
|---|---|---|
| `SameServerAsVision` | `true` | Reuse the type, address and key of the vision server. |
| `Provider`, `Endpoint`, `ApiKey` | `OpenAiCompatible`, `http://localhost:1234`, `null` | Dedicated server if `SameServerAsVision` is false; `Embedded` with the `bge-m3` model for the built-in model. |
| `Model` | `""` | Embedding model; empty = natural language search disabled. |
| `Timeout` | `00:02:00` | Maximum delay. |

### 5.4 Example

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

**Warning:** the API key, if any, is stored in plain text in this file.

## 6. Data model

### 6.1 General points

- **A single SQLite database** for all the photo libraries. Schema version in `PRAGMA user_version` (currently **34**, `PhotoDatabase.SchemaVersion`).
- **Signature**: `PRAGMA application_id = 0x50445642` ("PDVB"). A SQLite file that does not belong to PhotoDeepView (a Lightroom catalog, for example) is refused **before any write**; a database from a newer version of the software is also refused (`NewerDatabaseException`).
- Connection: `ForeignKeys = true` (cascading deletes), `PRAGMA journal_mode = WAL`, `PRAGMA trusted_schema = OFF` (the triggers and views of an imported database cannot call the application functions).
- **Added SQL functions**: `pdv_fold(texte)` (lowercase without accents, because `COLLATE NOCASE` only folds ASCII) and `pdv_under(chemin, racine)` ("Locations" filter).
- **Dates**: ISO 8601 text in UTC (`*_utc`). `taken_at` is the local time of the camera (EXIF), as in Lightroom.
- **Vectors**: BLOBs of normalized `float32` (length 1), so that cosine similarity becomes a dot product.
- Each parallel background task has its own connection; WAL mode allows one write and several simultaneous reads.

### 6.2 Relational schema

```
photos ─┬─< metadata               photos ─┬─< faces >── persons
        ├─< lightroom_refs                 │     └─< face_rejections >── persons
        ├─< annotations ── annotations_fts ├─< series_photos >── series
        ├── embeddings (1:1)               ├─< photo_keywords >── keywords ─< keyword_aliases
        ├── photos_fts (full-text index)   │                         └── keywords (parent_id)
        ├─< publish_texts                  ├─< print_records
        ├─< description_translations       ├── photo_tech (1:1), photo_nature (1:1)
        ├── description_proposals (1:1)    ├─< description_history, elements_history
        ├─< pending_faces                  ├── face_groups (per face)
        │                                  └── web_images (1:1) >── web_sites
                                                 ├─< web_image_pages
                                                 ├─< web_candidates >── photos (candidate_id)
                                                 └── photos (original_id)
standalone tables: exclusions, collections, saved_queries, trash, damaged_files, model_timings
```

### 6.3 Tables

#### `photos`: one row per indexed file

Images downloaded from a website are also rows of `photos` (their path is in the web cache), completed by `web_images`.

| Column | Type | Role |
|---|---|---|
| `id` | INTEGER PK | Identifier. |
| `path` | TEXT UNIQUE | Full path of the file. |
| `sha256` | TEXT, index | Content fingerprint (64 hexadecimal characters). Used to recognize a copy or a move. |
| `size_bytes` | INTEGER | File size. |
| `modified_utc` | TEXT | File modification date. Together with the size, tells whether the photo has changed. |
| `taken_at` | TEXT | Date taken (EXIF). |
| `camera_model` | TEXT | Camera. |
| `latitude`, `longitude` | REAL | GPS position. |
| `description` | TEXT | Description from the AI (or corrected), with its "Main subject:" and "Keywords:" lines. |
| `description_language`, `description_model` | TEXT | Language and model of the description. |
| `description_prompt`, `described_utc` | TEXT | Prompt sent and date of writing (v6). |
| `status` | INTEGER, index | 0 discovered, 1 metadata read, 2 described, 9 failed. |
| `updated_utc` | TEXT | Write marker: the AI only writes if it has not changed since it read it. |
| `user_edited` | INTEGER | 1 = record edited by hand, protected during reindexing (v2). |
| `color_mode` | INTEGER | 0 not analyzed, 1 color, 2 black and white, 3 toned monochrome (v3). |
| `elements` | TEXT | Inventory of visible elements, one line per category "Category: a, b" (v10). |
| `elements_model`, `elements_utc`, `elements_updated` | TEXT | Model, date and write marker of the inventory (v10). |
| `elements_edited` | INTEGER | 1 = inventory corrected by hand (v10). |
| `elements_error` | TEXT | Reason for a failure of the detailed analysis (v11). |
| `elements_prompt` | TEXT | Prompt sent for the detailed analysis (v22). |
| `phash` | INTEGER | 64-bit dHash visual fingerprint (v13, recomputed in v15). |
| `sharpness` | REAL | Sharpness (variance of the Laplacian) (v13). |
| `faces_utc` | TEXT | Date of the face search (v14). |
| `visual_signature` | BLOB | Visual signature of 159 `float32` (v16). |
| `dominant_colors` | TEXT | Dominant colors `RRGGBB:part;…` (v20). |
| `file_state` | INTEGER | State of the file: 0 available, 1 drive offline, 2 not found, 3 moved (found elsewhere, to be confirmed) (v26). |
| `file_checked_utc` | TEXT | Date of the last check of the file (v26). |
| `moved_to` | TEXT | New path proposed for a moved file (v26). |
| `indexed_utc` | TEXT | Date of the first indexing (v33; for older photos, date of their last write). |

Indexes: `sha256`, `status`, and `path COLLATE NOCASE` (v32: on Windows and macOS, two paths that differ only by case are the same file).

#### `metadata`: all the raw tags

| Column | Role |
|---|---|
| `photo_id` | → `photos.id` (cascade), index. |
| `directory` | MetadataExtractor group ("Exif IFD0", "XMP", "GPS"…). |
| `tag`, `value` | Name and readable value of the tag. |

#### `lightroom_refs`: photo ↔ Lightroom catalog

| Column | Role |
|---|---|
| `photo_id` | → `photos.id` (cascade). |
| `catalog_path` | Path of the `.lrcat`. |
| `lr_file_id` | `AgLibraryFile.id_local` in the catalog. |
| `lr_path` | Path of the photo as Lightroom stores it. |
| `match_kind` | 0 same path, 1 same name + same date (± 2 s), 2 same name only (v5). |

Primary key: (`photo_id`, `catalog_path`, `lr_file_id`).

#### `annotations`: chat answers validated by the user (v2)

`id`, `photo_id` (cascade), `title` (chosen title), `prompt` (question), `content` (answer, possibly corrected), `model`, `created_utc`.

#### FTS5 full-text index

| Virtual table | Columns | Source |
|---|---|---|
| `photos_fts` | `description`, `path`, `elements` | `photos`, kept up to date by the triggers `photos_ai`, `photos_ad`, `photos_au`. |
| `annotations_fts` | `title`, `content` | `annotations`, triggers `annotations_ai/ad/au`. |

`unicode61 remove_diacritics 2` tokenizer: accents are ignored.

#### `exclusions` (v4)

`path` (PK, `COLLATE NOCASE`), `added_utc`. Files removed from the index by the user and ignored by later indexings.

#### `embeddings`: natural language search (v7, v8, v9)

| Column | Role |
|---|---|
| `photo_id` | PK, → `photos.id` (cascade). |
| `model` | Embedding model (vectors from different models cannot be compared). |
| `text_hash` | Fingerprint of the model and of the indexed text: if it changes, the vector is recomputed. |
| `vector` | Vector of the whole text (description, elements, chat answers). |
| `keywords_vector` | Vector of the "Keywords" line and of the elements (v8). |
| `subject_vector` | Vector of the main subject (v9). |
| `updated_utc` | Date of the computation. |

#### `collections`: smart collections (v12, v23)

`id`, `name` (unique, NOCASE), `query`, `natural` (natural language search or not), `precision` (slider notch), `created_utc`, `locations` ("Locations" filter as JSON, v23), `tech_filter` (advanced search criteria as JSON, v26).

#### `saved_queries`: filter language queries (v27)

`id`, `name` (unique, NOCASE), `query` (neutral form, independent of the interface language), `created_utc`.

#### People (v14)

| Table | Columns |
|---|---|
| `persons` | `id`, `name` (unique, NOCASE), `created_utc`. |
| `faces` | `id`, `photo_id` (cascade, index), `x`, `y`, `w`, `h` (box as a fraction of the image, 0 to 1), `confidence`, `embedding` (ArcFace signature of 512 `float32`), `crop` (128 px JPEG thumbnail), `person_id` (→ `persons`, set to NULL if the person is deleted, index), `ignored`. |
| `face_rejections` | (`face_id`, `person_id`): "this face is not this person", so that it is not suggested again. |
| `face_groups` | `face_id` (PK), `root`: groups of unnamed faces kept between two openings of the People window, so that only new faces are compared (v29). |
| `pending_faces` | `photo_id`, box `x`, `y`, `w`, `h`, `person`, `ignored`: names and rejections coming from a human work backup, reapplied when the faces of the photo are detected (v26). |

No face is named automatically: the user confirms each name.

#### Series and projects (v17)

| Table | Columns |
|---|---|
| `series` | `id`, `name` (unique, NOCASE), `note`, `created_utc`. |
| `series_photos` | (`series_id`, `photo_id`) PK, `position` (chosen order). Index on `photo_id`. |

#### Keyword thesaurus (v18)

| Table | Columns |
|---|---|
| `keywords` | `id`, `name`, `parent_id` (→ `keywords`, tree structure), `pinned` (created by hand), `created_utc`. Name unique (NOCASE) per level. |
| `photo_keywords` | (`photo_id`, `keyword_id`, `source`) PK. `source`: 0 AI description, 1 IPTC/XMP metadata of the file, 2 Lightroom catalog, 3 user. |
| `keyword_aliases` | `alias` (PK), `keyword_id`: renamings, merges and reorganizations remembered for later synchronizations; `keyword_id` NULL = discarded keyword. |

The thesaurus only exists in the database: nothing is written to the files or to Lightroom.

#### `publish_texts`: publication texts (v19)

(`photo_id`, `kind`, `language`) PK, `text`, `model`, `updated_utc`. `kind`: `caption` (caption), `social` (social networks), `alt` (alternative text, 250 characters at most). An empty text deletes the row.

#### `print_records`: prints and sales (v21)

`id`, `photo_id` (cascade, index), `kind` (0 print, 1 sale), `date`, `format`, `support`, `edition_no`, `edition_size`, `quantity`, `price`, `currency`, `client`, `place`, `note`, `created_utc`.

#### `description_translations` (v21)

(`photo_id`, `language`) PK, `text`, `source_hash` (fingerprint of the translated description: if it changes, the translation is stale), `model`, `user_edited` (corrected by hand, never retranslated without a request), `updated_utc`. The original description is never modified.

#### `photo_tech`: technical values for advanced search (v26)

`photo_id` (PK, cascade), `make`, `lens`, `focal_mm`, `focal35_mm`, `aperture`, `iso`, `exposure_s`, `width`, `height`, `rating` (XMP rating), `label` (XMP color label). Filled from the metadata at indexing time (and backfilled for photos already in the database during the migration).

#### `photo_nature`: kind of image (v30)

`photo_id` (PK, cascade), `nature` (0 unknown, 1 photo, 2 illustration, 3 drawing, 4 screenshot, 5 document, 6 AI image), `confidence`, `source` (0 none, 1 metadata, 2 AI, 3 image analysis, 4 user), `reason`, then each clue separately: `meta_nature`/`meta_confidence`/`meta_reason`, `look_nature`/`look_confidence`/`look_reason`, `ai_nature`/`ai_model`; `user_edited`, `checked_utc`, `updated_utc`. Index on `nature`.

#### Versions of the AI analyses (v28, v34)

| Table | Columns |
|---|---|
| `description_proposals` | `photo_id` (PK): new description proposed by another model (`description`, `language`, `model`, `prompt`, `created_utc`), awaiting the user's opinion; `old_description`, `old_model`, `old_described_utc`: what it would replace. |
| `description_history` | `id`, `photo_id`, `description`, `language`, `model`, `prompt`, `described_utc`, `replaced_utc`, `batch`: old descriptions kept after a replacement, to go back (per photo or per batch). |
| `elements_history` | `id`, `photo_id`, `elements`, `model`, `prompt`, `elements_utc`, `edited`, `replaced_utc`, `batch`: old inventories (v34). 5 versions at most per photo. |

#### `trash`: trash (v26)

`id`, `photo_id`, `path`, `sha256`, `reason`, `deleted_utc` (index), `payload` (the whole record as JSON: description, inventory, faces and names, keywords, series, sales, texts, etc.). A photo removed from the index stays there for `TrashRetentionDays` days (30 by default) and can be restored. The files themselves are never touched.

#### `damaged_files` (v31)

`path` (PK), `size_bytes`, `modified_utc`, `reason`, `checked_utc`: empty or damaged files, reported once then ignored as long as their size and date do not change.

#### `model_timings`: model performance (v25)

`id`, `server` (host:port, or "PhotoDeepView" for the built-in model), `model`, `task` (description, detailed analysis, etc.), `seconds`, `ok`, `at_utc`. Index (`model`, `server`, `task`). Feeds File › Model performance.

#### Websites (v23, v24)

| Table | Columns |
|---|---|
| `web_sites` | `id`, `url` (unique), `host`, `cache_folder`, `page_limit` (200 by default), `pages_crawled`, `last_crawl_utc`, `created_utc`. |
| `web_images` | `photo_id` (PK, → `photos`, the downloaded image), `site_id` (→ `web_sites`, cascade, index), `image_url`, `page_url`, `alt_text`, `original_id` (→ `photos`, the original in the library, set to NULL if deleted, index), `match_score`, `match_kind`, `fetched_utc`. |
| `web_image_pages` | (`photo_id`, `page_url`): all the pages where the image appears. |
| `web_candidates` | (`photo_id`, `candidate_id`) PK, `score`, `ai_verdict` (1 yes, 0 no, NULL not compared), `ai_score`: up to 5 possible originals per image (v23, recreated if missing in v24). |

`match_kind`: 0 none, 1 same file, 2 same image (other size or compression), 3 probable link (with a percentage), 4 chosen by hand, 5 rejected by the user, 6 confirmed by the AI.

### 6.4 Useful queries

```sql
-- Version and signature of a database
PRAGMA user_version;          -- 34
PRAGMA application_id;        -- 1346651714 (0x50445642)

-- Described photos by model
SELECT description_model, count(*) FROM photos WHERE status = 2 GROUP BY 1;

-- Photos without a Lightroom catalog
SELECT path FROM photos p WHERE NOT EXISTS (SELECT 1 FROM lightroom_refs r WHERE r.photo_id = p.id);

-- Full-text search (accents ignored)
SELECT p.path FROM photos_fts f JOIN photos p ON p.id = f.rowid WHERE photos_fts MATCH 'plage coucher';
```

To inspect a database, open a **copy** (or the database with the application closed) with `sqlite3` or DB Browser for SQLite. The functions `pdv_fold` and `pdv_under` do not exist outside the application.

## 7. Migrations and backups

### 7.1 Schema history

| Version | Software | Change |
|---|---|---|
| 1 | 0.1–0.2 | `photos`, `metadata`, `lightroom_refs`, `photos_fts`; `application_id` signature. |
| 2 | 0.1–0.2 | `photos.user_edited`; `annotations` and `annotations_fts`. |
| 3 | 0.1–0.2 | `photos.color_mode`. |
| 4 | 0.1–0.2 | `exclusions`. |
| 5 | 0.1–0.2 | `lightroom_refs.match_kind`. |
| 6 | 0.1–0.2 | `photos.description_prompt`, `described_utc`. |
| 7 | 0.1–0.2 | `embeddings`. |
| 8 | 0.1–0.2 | `embeddings.keywords_vector`. |
| 9 | 0.1–0.2 | `embeddings.subject_vector`. |
| 10 | 0.1–0.2 | `photos.elements*`; `photos_fts` recreated with the `elements` column. |
| 11 | 0.1–0.2 | `photos.elements_error`. |
| 12 | 0.3 | `collections`. |
| 13 | 0.4 | `photos.phash`, `sharpness`. |
| 14 | 0.5 | `persons`, `faces`, `face_rejections`, `photos.faces_utc`. |
| 15 | 0.6.1 | Visual fingerprints cleared (new horizontal + vertical dHash algorithm), recomputed. |
| 16 | 1.4 | `photos.visual_signature`. |
| 17 | 1.5 | `series`, `series_photos`. |
| 18 | 1.6 | `keywords`, `photo_keywords`, `keyword_aliases`. |
| 19 | 1.7 | `publish_texts`. |
| 20 | 1.8 | `photos.dominant_colors`. |
| 21 | 1.9 | `print_records`, `description_translations`. |
| 22 | 1.9.3 | `photos.elements_prompt`. |
| 23 | 2.0.0 | `collections.locations`; `web_sites`, `web_images`, `web_candidates`, `web_image_pages`. |
| 24 | 2.0.1 | `web_candidates` recreated if missing (database moved to v23 with a preview version). |
| 25 | 2.2.0 | `model_timings`. |
| 26 | 2.6.0 | `photo_tech` (backfilled from the metadata), `trash`, `pending_faces`; `photos.file_state`, `file_checked_utc`, `moved_to`; `collections.tech_filter`. |
| 27 | 2.7.0 | `saved_queries`. |
| 28 | 2.8.0 | `description_proposals`, `description_history`. |
| 29 | 2.9.1 | `face_groups`. |
| 30 | 2.10.0 | `photo_nature`. |
| 31 | 2.10.8 | `damaged_files`. |
| 32 | 2.10.13 | `ix_photos_path_nocase` index. |
| 33 | 2.11.1 | `photos.indexed_utc`. |
| 34 | 2.13.0 | `elements_history`. |

### 7.2 How it works

When a database is opened, `PhotoDatabase.EnsureSchema`:

1. reads `user_version`; refuses a newer database or a foreign SQLite file;
2. if the database already exists in an older version, **copies it** (`<base>.v<N>.bak`, SQLite backup API, never overwritten);
3. applies all the missing steps in **a single transaction** (`if (current < N)`), then writes the new version. Since version 25, the steps are written so that they can be replayed without error (`CREATE TABLE IF NOT EXISTS`, `AddColumnIfMissing`).

**Rule for developers:** a published step must never be modified again, because some databases may have already applied it. Any fix goes through a new version (like 24, which catches up with 23). An updated database can no longer be opened with an older version of the software. To add a version: increment `SchemaVersion`, add the `if (current < N)` block, update this documentation and add a migration test.

### 7.3 Backup, transfer, shutdown

- **`.pdvarchive` archive** (section 4.3): on import, the archive is extracted to a temporary file next to the destination, checked (signature, valid SHA-256 fingerprints, only known triggers, no view), migrated if needed, and its root folders are replaced if the user asks (`PathRemapper`: photos, exclusions, Lightroom catalogs); an existing database is backed up first. Network paths `\\serveur\…` are only contacted with the user's consent.
- **Consistent copy**: `PhotoDatabase.BackupTo` uses the SQLite backup API (WAL journal included), without modifying the database.
- **Shutdown**: watching is stopped, the running task is cancelled and awaited (20 s at most), then `PRAGMA wal_checkpoint(TRUNCATE)` on the PhotoDeepView database: the `.db` file is then complete on its own.

## 8. Indexing a photo

### 8.1 One or two passes

`IndexingMode` setting (2.4):

- **Quick pass, then the AI** (default): all photos are first indexed without AI (metadata, fingerprint, colors, kind, faces, Lightroom link), on several cores (`QuickPassThreads`, each worker with its own connection to the database). The AI pass then describes the waiting photos, in the order of the priority queue (`DescriptionPriority`: dates, folders, plugged-in drives, XMP rating, Lightroom, series, collection, people, keyword, camera, format, etc.), otherwise in the order of the folders in the list.
- **A single pass**: each photo is indexed then described before the next one.
- **Quick pass only**: the AI is started later (File › Describe photos without a description).

Before any processing, `PhotoScanner` applies the `ScanRules` (development and system folders, software folders, images smaller than 300 px except RAW) and the exclusions; empty or damaged files (`DamagedFiles`) are reported once then ignored as long as they do not change.

### 8.2 Steps for one photo

`IndexingPipeline.ProcessAsync`, for each selected file:

```
1. Existing record, described, same size and same date?
     └─ yes: complete what is missing (color, fingerprint, faces), link to Lightroom, done.
2. SHA-256 of the file.
3. Metadata (MetadataExtractor): date, camera, GPS, and all the tags.
4. Color / black and white / toned analysis (on the computer).
5. Record edited by hand? → keep the user's date, camera, GPS and description.
6. Same SHA-256 already described elsewhere (copy, move)? → description copied, no AI call.
7. Save (UpsertPhoto) and replace the metadata.
8. Not yet described: image prepared → vision model → description (SetAiDescription, only if
   the record was not modified during the response) → detailed analysis if requested.
9. Visual fingerprint, signature, dominant colors (VisualFingerprinter); technical values
   (photo_tech); kind of image (metadata, pixel analysis, "NATURE:" line from the model).
10. Faces (FaceAnalyzer), if enabled.
11. Lightroom link (LightroomIndex.Find) → lightroom_refs.
```

After indexing, the application computes the missing embeddings, synchronizes the keywords and prepares the offline previews.

### 8.3 Formats

| Category | Extensions | Processing |
|---|---|---|
| Direct | `.jpg`, `.jpeg`, `.png`, `.webp` | Simply downscaled. |
| To convert | `.heic`, `.heif`, `.tif`, `.tiff` | Decoded by Magick.NET (libheif, libtiff). |
| RAW | `.dng`, `.cr2`, `.cr3`, `.nef`, `.arw`, `.raf`, `.orf`, `.rw2`, `.pef`, `.srw` | Largest embedded JPEG preview (`EmbeddedJpegExtractor`); failing that (preview < 1000 px), development by LibRaw via Magick.NET. |

### 8.4 Image sent to the model

`MagickImagePreparer`: JPEG quality 85, EXIF orientation applied, long side reduced to `Vision.ImageMaxSide` (1536 px by default). The thumbnail is never sent to the model.

### 8.5 What is computed without AI

| Computation | Class | Storage |
|---|---|---|
| Color / black and white / toned (Cb/Cr chrominance at 256 px) | `ColorAnalyzer` | `photos.color_mode` |
| 64-bit dHash fingerprint and sharpness | `VisualFingerprinter` | `photos.phash`, `sharpness` |
| Visual signature (colors, composition, light, edges) | `ImageSignature` | `photos.visual_signature` |
| Dominant colors (k-means in Lab, 6 at most) | `DominantColors` | `photos.dominant_colors` |
| Faces: SCRFD detection (confidence ≥ 0.6, side ≥ 36 px), ArcFace signature | `FaceAnalyzer` | `faces` |
| Kind of image from the metadata (camera, IPTC source type, C2PA, generator software, name, screen size) and the pixels (flat areas, shades) | `NatureFromMetadata`, `ImageLook` | `photo_nature` |

## 9. Vision model: Ollama and OpenAI-compatible API

Three types of "server" (`VisionProvider`): **Ollama**, **OpenAI-compatible** (LM Studio, llama.cpp, vLLM, LocalAI, etc.) and **Embedded**, the built-in model. The latter (`EmbeddedEngine`) runs llama.cpp inside the process through LLamaSharp: loading on the first request (free memory checked), context of 8192 tokens (16,384 at most), image limited to 2048 tokens with a graphics card and 1024 without, JSON answers constrained by a GBNF grammar derived from the schema (`JsonSchemaGrammar`), unloading after 10 minutes of inactivity. `CrashGuard` avoids automatically reloading a model whose loading made the application close.

For the servers:

| | Ollama | OpenAI-compatible (LM Studio…) |
|---|---|---|
| Chat | `POST /api/chat`, image in base64 in `images`, `stream: false` | `POST /v1/chat/completions`, image as `data:image/jpeg;base64,…` in an `image_url` block, `stream: false` |
| Options | `options.num_predict`, `temperature`, `repeat_penalty`; `format` = JSON schema | `max_tokens`, `temperature`, `repeat_penalty`; `response_format` `json_schema` (sent again without a schema if the server answers 400) |
| Model list | `GET /api/tags` | `GET /v1/models` (LM Studio 0.4+: `GET /api/v1/models` for the types) |
| Embeddings | `POST /api/embed` | `POST /v1/embeddings` |
| API key | - | `Authorization: Bearer <ApiKey>` |
| Loading a model | automatic | LM Studio 0.4+: `POST /api/v1/models/load` if the server answers "No models loaded" |

Uses of the model:

| Function | Image sent | Class |
|---|---|---|
| Description (3 to 5 sentences, "Main subject:", "Keywords:") | yes | `PromptBuilder`, `IndexingPipeline`, `PhotoRedescriber` |
| Detailed analysis (JSON by category: people, body, clothing, animals, objects, nature, place, vehicles, other) | yes | `ContentAnalyzer` |
| Free chat about a photo (answer saved only if the user validates it) | yes, on the first message | `PhotoChatSession` |
| Interpretation of the search into JSON criteria | no | `QueryInterpreter` |
| Re-reading of the results | no | `AiReranker` |
| Visual check of the results | yes | `VisualReranker` |
| Translation of descriptions | no | `DescriptionTranslator` |
| Publication texts | no | `PublishingTextWriter` |
| Exhibition order | no | `ExhibitionOrder` |
| Confirmation of a web original (two images side by side, 768 px) | yes | `WebOriginalVerifier` |

Responses are capped at 64 MB (`HttpClients.MaxResponseBytes`); the `<think>` blocks of reasoning models are ignored. The description ends with a "NATURE: …" line (in English) which is removed from the saved text and becomes a clue for `photo_nature`.

Right-click › **AI analysis** (2.13, `AnalysisPlan`): description and/or detailed content of chosen photos, with the model of your choice, redoing everything or only what is missing or comes from another model; replaced versions go to `description_history` / `elements_history` (5 at most) for "Revert to previous version". **Compare descriptions between models** (2.8) stores the new descriptions in `description_proposals`: nothing is replaced without approval, and never in a batch for a record corrected by hand.

## 10. Search

- **Classic search**: FTS5 on `photos_fts` and `annotations_fts`, plus file name and path (`pdv_fold`), names of people and thesaurus keywords (descendants included, via a recursive CTE).
- **Filter language** (2.7, `Search/Filters`): an input that starts with `?` is a precise query, for example `? personne:Marie et note>=4 pas motclé:mariage`. Fields and operators form a closed list (`FilterVocabulary`), types are checked, values are passed as SQL parameters; saved queries (`saved_queries`) are stored in a form independent of the language.
- **Advanced search** (2.6): camera, lens, focal length, aperture, ISO, shutter speed, dates, orientation, format, faces, file state (`TechnicalFilter` on `photo_tech`), can be combined with the other searches and saved in a collection (`tech_filter`).
- **List without a search** (2.11): the whole database, loaded page by page (`PhotoDatabase.Browse`), in the `ResultsOrder` order.
- **Natural language search** (`SemanticSearch`): the sentence is cleaned up ("I'm looking for a photo of…"), interpreted into criteria (`QueryPlan`, by the AI or by rules), then three rankings are merged (Reciprocal Rank Fusion): embedding similarity (whole text, keywords, subject), FTS5 keywords (inflected forms, synonyms) and exact phrases, plus the inventory of elements. `CriteriaCheck` rules out contradictions ("clothed" for "nude"). Options: re-reading by the AI, visual check. Precision slider with 5 notches.
- **Embedding computation**: `EmbeddingIndexer`, in batches of 16, after each indexing and before each search; a vector is recomputed when the text or the model changes (`text_hash`).
- **Similar photos and search by image**: comparison of the visual signatures in memory (brute force, a few milliseconds for tens of thousands of photos).
- **Color search**: ΔE distance between the dominant colors and the chosen color.
- **"Locations" filter**: SQL condition `pdv_under(path, racine)` on the chosen folders, drives and websites.

The thresholds and weightings are detailed in the [design notes (French)](../architecture.md), sections 5 bis to 5 ter.

## 11. Lightroom Classic

A `.lrcat` catalog is a SQLite database. `LightroomCatalogReader` opens it **read-only**:

```sql
SELECT f.id_local, r.absolutePath, fo.pathFromRoot, f.idx_filename, …
FROM AgLibraryFile f
JOIN AgLibraryFolder fo ON fo.id_local = f.folder
JOIN AgLibraryRootFolder r ON r.id_local = fo.rootFolder
```

- Full path = `absolutePath` + `pathFromRoot` + `idx_filename`. When they exist, the date (`Adobe_images.captureTime`) and the camera (`AgHarvestedExifMetadata`) are used for matching by name.
- Keywords: `AgLibraryKeyword` / `AgLibraryKeywordImage`, with their hierarchy.
- Catalog locked by an open Lightroom (`SQLITE_BUSY` / `SQLITE_LOCKED`): temporary copy of the `.lrcat` (and its `-wal`), read then deleted.
- `LightroomIndex` loads all the catalogs of the `LightroomFolder` folder into memory. Matching: exact path, otherwise same name + same date (± 2 s) + same camera, otherwise same name only.
- `PathNormalizer`: `/` everywhere, lowercase, Unicode in composed form (macOS sometimes decomposes accents), then `LightroomPathMappings` mappings (e.g. `D:/Photos` ↔ `/Volumes/Photos`).

## 12. Other modules

| Module | How it works |
|---|---|
| Duplicates (`DuplicateFinder`) | Identical: same SHA-256. Similar: Hamming distance of the dHashes ≤ 7. Bursts: same camera, ≤ 3 s apart, distance ≤ 16. Nothing is deleted: "remove from index" adds the path to the exclusions. |
| People (`FaceClustering`) | Grouping of unnamed faces (cosine ≥ 0.45), suggestions toward a named person (≥ 0.40), except recorded rejections. |
| Series (`SessionSuggester`) | Proposed sessions: gap > 2 h or > 3 km between consecutive photos, at least 4 photos. |
| Exhibition order (`ExhibitionOrder`) | By the AI (narrative, from the descriptions) or by visual transitions (nearest neighbor on the signature). |
| External drives (`VolumeInfo`, `FileChecker`) | Four states saved in `photos.file_state`: available, offline (drive unplugged: record, thumbnail and preview remain viewable), moved (to be confirmed) or not found. Moved files are found in three steps: name + size + date, then date + image, then identical content. |
| Photo locations (`LocationMapping`) | "Old folder → new folder" table (Mac ↔ Windows, other drive) with a preview before applying, for the photos and the Lightroom catalogs. |
| Trash | Removing a photo from the index puts it in `trash` with its whole record, restorable for 30 days. |
| Human work (`HumanWork`) | JSON export of everything the user has done (photos recognized by SHA-256), automatic daily backup, re-import after a reindexing or into another database. |
| Kind of images (`Nature/`) | Classification photo / illustration / drawing / screenshot / document / AI image from three clues (metadata, pixels, model), can be corrected by hand. |
| Performance (`ModelBenchmark`, `ThroughputMeter`) | Live speed per server in the banner; speed test and history of durations (`model_timings`). |
| Names of people (`NameSuggester`) | Auto-completion, accents and case ignored. |
| Watching (`FolderWatcher`) | `FileSystemWatcher` per folder; batches reported after 10 s of quiet. A photo deleted outside the software is never removed from the database. |
| Exports | `ContactSheet` (QuestPDF, A4), `CsvExporter` (formula injection protection), `HtmlExporter` (offline, strict Content-Security-Policy, escaped values), `PhotoCopier` (never overwrites). |
| Statistics, timeline | Computed read-only (`PhotoDatabase.Statistics`, `TimelineBuilder`). |
| Update (`UpdateChecker`) | One request to `api.github.com/repos/grmic/PhotoDeepView/releases`, only on demand (Help › Check for updates). Nothing is downloaded or installed. |

## 13. Website indexing

To find where a photo is published on one's own website. Three steps (`WebSiteIndexer`):

1. **Reading the site** (`WebCrawler`), like a visitor, without JavaScript: `robots.txt` respected ("PhotoDeepView" group, otherwise "*", RFC 9309), sitemaps (`sitemap`, 20 at most, no DTD or external entity), then links of pages on the same host (with or without `www.`). Images kept: `<img>` (with `srcset` and lazy loading), `<picture>`, `og:image`, links to images, `background-image`.
2. **Download** (`WebImageDownloader`) into the `<base>-web/` cache: once per address, JPEG/PNG/WebP recognized from their content, images smaller than 400 px ignored. The images are then **indexed like photos** (description, fingerprint, etc.).
3. **Recording and search for the original** (`WebOriginalMatcher`), ignoring file names: same file (SHA-256), same image (dHash ≤ 10 and signature ≥ 0.85), or probable link (probability ≥ 0.5, shown as a percentage); 5 candidates at most (≥ 0.3). Probable links can be confirmed by the AI model (`WebOriginalVerifier`: 3 candidates at most, confidence ≥ 0.6). The user's choices (`Manual`, `Rejected`) are never replaced.

Default limits (`WebCrawlOptions`): 200 pages (ceiling 5000), 3000 images, pages ≤ 8 MB, images ≤ 40 MB, 500 ms pause between two requests (or the `Crawl-delay`, 10 s at most). Images that have disappeared from the site are only removed after a complete read.

HTTP client (`WebHttp`): User-Agent `PhotoDeepView/<version> (+https://github.com/grmic/photodeepview)`, 5 redirects at most, no proxy, and **each connection is checked**: only public Internet addresses are accepted, except the host of the site given by the user. A page or a redirect therefore cannot cause the router, the NAS or the computer itself to be contacted.

Removing a site deletes its images from the database (never the photos of the library) and its cache (only files located inside the cache folder, symbolic links resolved).

## 14. Background tasks, priorities and parallelism

- **One background task at a time** (indexing, detailed analysis, new description, fingerprints, etc.), shown in a banner with Pause and Stop. Pause waits for the current photo to finish. An export can run at the same time.
- **Unreachable server** (`ResilientVisionClient`, `ServerHealth`, 2.1): the photo is not counted as failed; PhotoDeepView waits for the server to come back at increasing intervals, up to `ServerWaitMinutes` (30 min by default), then sets it aside. With several servers, a working server takes over the photo from a failed server. An error that would happen again (model not found, key refused) is not retried.
- **No sleep mode** (`SleepInhibitor`) during a task: `caffeinate -i -m -s -w <pid>` on macOS, `SetThreadExecutionState` on Windows, `systemd-inhibit` on Linux.
- **Retry on error** (`BatchRunner`): timeout, HTTP error or busy database → wait of 10 s, 30 s, 1 min, then 2 min, three attempts at most per photo, then the photo is counted as failed and the task continues. Only a stop requested by the user interrupts the task.
- **User priority** (`ModelGate`): search and chat go before background tasks, which wait until no user request is in progress before sending the next photo.
- **Several AI servers**: one worker per server (main + enabled `ExtraVisionServers`), each with its own SQLite connection and its own client; photos are distributed as they come (`IndexingPipeline.RunParallelAsync`).
- **Concurrent writes**: the AI only writes a description or an inventory if the marker (`updated_utc`, `elements_updated`) has not changed since the read; a correction made while the model is answering takes precedence.

## 15. Network and privacy

| Destination | When | Data sent |
|---|---|---|
| Configured AI servers (localhost or local network) | Indexing, search, chat, AI tasks | Downscaled images, descriptions, questions. |
| `api.github.com` | Only on Help › Check for updates | A GET request, generic User-Agent, no personal data. |
| Website given by the user | Only when indexing a website | Visitor requests (pages, images). |
| `huggingface.co` (and its file servers) | Only when downloading a built-in model requested in the models window | GET requests for the model files. |

No other connection: faces are analyzed locally, ONNX Runtime telemetry is turned off at startup (`OnnxTelemetry`: `ORT_DISABLE_TELEMETRY=1` in the native environment, plus `DisableTelemetryEvents` on Windows), and Microsoft.Testing.Platform telemetry is removed from the test project. To also turn off the telemetry of the build tools: `DOTNET_CLI_TELEMETRY_OPTOUT=1` and `AVALONIA_TELEMETRY_OPTOUT=1`.

Exchanges with an AI server on the local network use plain (unencrypted) HTTP: reserve this for a trusted network.

## 16. Security

Measures in place (audit of version 1.9, fixed in 1.9.2):

- **ImageMagick** (`MagickSecurity`, applied before any use of Magick.NET): only photo formats are allowed (a ".jpg" containing SVG, PostScript or MSL is refused), no external program, side ≤ 60,000 px, 64 images at most per file.
- **Imported database** (`PhotoDatabase.ImportChecks`): signature checked, SHA-256 fingerprints of 64 hexadecimal characters (otherwise a thumbnail name could escape the folder), only known triggers accepted, no view, `trusted_schema = OFF`, network paths contacted only with consent.
- **SQL**: parameterized queries everywhere; the filter language is parsed then checked (closed list of fields and operators) before producing SQL, with values always passed as parameters.
- **Archives to share**: authenticated AES-256-GCM encryption by blocks (modified, truncated or reordered archive refused), optional anonymization, previews re-encoded without metadata.
- **Built-in models**: address pinned to a specific revision of the repository and SHA-256 fingerprint verified before use.
- **HTTP responses** capped (64 MB for the AI, 8 MB per page and 40 MB per image for the web); archive manifest ≤ 1 MB; free disk space check before an import.
- **Web**: connections limited to public addresses (protection against request forgery toward the local network), `robots.txt` respected, XML read without DTD.
- **Exports**: HTML escaped with a Content-Security-Policy that forbids any external loading; CSV protected against formulas.
- **Opening files**: paths passed as arguments, never to a shell (`FileLauncher`).
- **Release**: GitHub actions pinned by commit hash, `SHA256SUMS.txt` file attached to each Release.

Known limitations: the API key is stored in plain text in `settings.json`; traffic to an AI server on the local network is not encrypted; text visible in a photo can influence the model's answer (prompt injection); the applications are not signed with a paid certificate (ad hoc signature on Mac, SmartScreen warning on Windows).

## 17. Interface translation

- Window texts: `src/PhotoDeepView.App/Resources/Strings.resx` (French, neutral language) and `Strings.en.resx` (English, `en/` satellite assembly).
- Code messages (App and Core, exports included): `L.T("texte français")` and `L.F("… {0}", …)`, the French text serving as the key; translations in `src/PhotoDeepView.Core/Localization/English.cs`.
- `UiLanguage.Apply()` sets the language at startup from `UiLanguage`.
- The prompts, the search lexicon and the element categories remain stored in French in the database; the categories are translated for display.
- To add a language: a `Strings.xx.resx` file, a dictionary like `English.cs` and an entry in `AppSettings.AvailableUiLanguages`. `LocalizationTests` checks that each text has its translation with the same `{n}` parameters.

## 18. Build, test, release

### 18.1 Build and run

```bash
dotnet build
dotnet run --project src/PhotoDeepView.App
dotnet run --project src/PhotoDeepView.App -- --self-test rapport.txt   # checks the native libraries
```

`Directory.Build.targets` sets the `RuntimeIdentifier` to that of the machine: `bin` only contains the native libraries of one platform (about 200 MB instead of 1.3 GB). See also [Installing from source](installation.md).

### 18.2 Tests

```bash
dotnet test                                                     # the whole solution
dotnet test --project tests/PhotoDeepView.Core.Tests            # the test project alone
dotnet test --project tests/PhotoDeepView.Core.Tests -- --filter-method "*Lightroom*"
```

- xUnit v3 with Microsoft Testing Platform (declared in `global.json`), more than 600 tests (604 in 2.13.0, counting each case of parameterized tests) split into two projects. **Interface** (`PhotoDeepView.App.Tests`, 2.11): the real main window without a display (scrolling to the last photo, thumbnails, order, list during indexing), with a temporary data folder (`PHOTODEEPVIEW_DATA_FOLDER`). **Core** (`PhotoDeepView.Core.Tests`), including the built-in model with a mini GGUF model: scanning, RAW, conversions, color, database and migrations, rejection of foreign files, Lightroom (mini-catalog), Ollama and OpenAI clients (simulated server), search (evaluation set in French), faces (scikit-image images), duplicates, exports, archives, security, websites (simulated server), interface translations.
- The tests contact no external server; one test checks that face analysis queues no telemetry event.
- On Windows, build test paths with `Path.GetFullPath`.

### 18.3 Continuous integration (`.github/workflows/ci.yml`)

- Pull request: build and tests in Release on **Windows** only (this is what decides the merge).
- After merge into `main`: Windows and **macOS**; the macOS job never blocks (`continue-on-error`, queues are often long).
- `concurrency` cancels stale runs; read-only permissions.

### 18.4 Release (`.github/workflows/release.yml`)

Triggered by a Release published on github.com, a `v*` tag or a manual run:

1. **Windows**: `dotnet publish -r win-x64 --self-contained` as a single compressed file → `PhotoDeepView-vX.Y.Z-Windows-x64.exe`, checked by `--self-test`.
2. **macOS**: `dotnet publish -r osx-arm64 --self-contained`, `PhotoDeepView.app` bundle (`packaging/macos/Info.plist`, `.icns` icon), ad hoc signature (`codesign --sign -`), checked by `--self-test`, zipped with `ditto` → `PhotoDeepView-vX.Y.Z-macOS-AppleSilicon.zip`.
3. **Release**: `SHA256SUMS.txt`, notes taken from `packaging/release-notes.md`. A tag containing "-" produces a pre-release.

To change the version: `<Version>` in `Directory.Build.props` (shown in "About" and compared by the update check), then `CHANGELOG.md`.

### 18.5 Documentation screenshots

`dotnet run --project tools/PhotoDeepView.Screenshots` creates a demo database and regenerates the images in `docs/images` without a display (Avalonia Headless); `PDV_LANG=en` for the English screenshots (`docs/images/en`).

## 19. Troubleshooting

| Symptom | Probable cause | What to do |
|---|---|---|
| "This file is not a PhotoDeepView database" | SQLite file from another software (Lightroom catalog, etc.) | Choose a PhotoDeepView `.db` file or create a new one. The file was not modified. |
| Database refused because it is newer | Database opened by a newer version | Update PhotoDeepView. |
| "The model did not answer in time" | Slow model, image too large, busy server | Increase `Vision.Timeout`, reduce `ImageMaxSide`, choose a lighter model. The photo will be retried at the next indexing. |
| "No models loaded" (LM Studio) | "Just-in-time" loading disabled | The application requests the loading itself (LM Studio 0.4+); otherwise load the model in LM Studio. |
| Embedding model refused in LM Studio | MLX version seen as an LLM | Use the GGUF version (for example bge-m3). |
| Network server unreachable | The server only listens on localhost | Ollama: `OLLAMA_HOST=0.0.0.0`; LM Studio: enable "Serve on Local Network". |
| No Lightroom link | Different paths (other system, other drive) | Fill in `LightroomPathMappings` (Settings › Lightroom). |
| Faces not detected | ONNX models missing (`bin/onnx`) | `PhotoDeepView --self-test` tells what is missing. |
| Unexpected error | - | Help › Error log, or `logs/` in the data folder. |
| The built-in model refuses to load | Not enough memory, or previous crash (`modele-en-chargement.txt`) | Choose a smaller model in File › Built-in AI models…; the window shows what fits in memory. |
| Settings back to their default values | Unreadable `settings.json` | Recover whatever is useful from `settings.json.illisible-…`. |
| Database after a failed migration | - | The `<base>.v<N>.bak` copy next to the database is the state from before: close the application, rename it to `.db`. |
