# PhotoDeepView : architecture

_Version 0.3, 12 décembre 2026._

## 1. Choix techniques

| Sujet | Choix | Pourquoi |
|---|---|---|
| Langage et runtime | **C# / .NET 10** (LTS, support jusqu'en novembre 2028) | Natif sur Apple Silicon et Windows. .NET 11 est sorti mais n'est supporté que 18 mois. |
| Interface | **Avalonia UI 12**, MVVM avec CommunityToolkit.Mvvm | Rendu identique sur macOS et Windows, plus mûr que MAUI sur Mac. |
| Base de données | **SQLite** via Microsoft.Data.Sqlite, **FTS5** pour la recherche | Un fichier, aucun serveur. FTS5 est inclus dans le SQLite fourni. |
| Images | **Magick.NET** (ImageMagick, avec LibRaw et libheif) + extraction maison de l'aperçu JPEG des RAW | Une seule bibliothèque pour HEIC, TIFF et RAW, avec des binaires natifs pour macOS arm64, Windows x64 et ARM64. Licence Apache 2.0. |
| Métadonnées | **MetadataExtractor** | Lit EXIF, IPTC, XMP, GPS, ICC et les notes des fabricants dans JPEG, HEIC, PNG, TIFF et la plupart des RAW. |
| IA vision | Client HTTP maison pour **Ollama** et l'**API compatible OpenAI** | Deux formats d'appel couvrent Ollama, LM Studio, llama.cpp, vLLM, LocalAI. |
| Visages | **FaceAiSharp** (MIT) avec **ONNX Runtime** : détection SCRFD 2.5G, signature ArcFace ResNet100 (int8) | Modèles livrés en paquets NuGet, exécutés en local sur macOS arm64 et Windows x64. Modèles InsightFace : usage non commercial. |
| PDF | **QuestPDF** (licence Community : gratuite pour un particulier ou une entreprise de moins d'un million de dollars de chiffre d'affaires) | Mise en page déclarative, polices intégrées, binaires natifs macOS et Windows. PDFsharp est passé sous AGPL. |
| Lightroom | Lecture SQLite directe du `.lrcat` | Un catalogue Lightroom Classic est une base SQLite. |
| Tests | xUnit v3, Microsoft Testing Platform | Standard actuel de .NET 10. |

**Pourquoi une application de bureau et pas une application web :** le logiciel lit des dossiers et des catalogues locaux, lance des traitements de plusieurs heures et parle à un serveur IA du réseau local. Une application web aurait besoin d'un serveur local en plus et d'un accès restreint au disque. Si un accès web est utile un jour, une petite API ASP.NET Core pourra réutiliser le même noyau.

## 2. Organisation de la solution

```
PhotoDeepView.slnx
├── src/
│   ├── PhotoDeepView.Core/        Noyau sans interface : toute la logique métier
│   │   ├── Scanning/              Parcours des dossiers, formats reconnus
│   │   ├── Hashing/               Empreinte SHA-256
│   │   ├── Metadata/              Lecture EXIF/IPTC/XMP/GPS
│   │   ├── Imaging/               Aperçu des RAW, conversion, vignettes, analyse couleur
│   │   ├── Settings/              Réglages (settings.json)
│   │   ├── Vision/                Clients Ollama / compatible OpenAI, consigne, session de chat
│   │   ├── Lightroom/             Lecture des .lrcat, normalisation des chemins, index
│   │   ├── Storage/               Base SQLite et recherche FTS5
│   │   └── IndexingPipeline.cs    Enchaînement des étapes
│   └── PhotoDeepView.App/         Interface Avalonia : menu, liste avec vignettes, fiche, métadonnées, chat, paramètres
│       └── Resources/Strings.resx Tous les textes de l'interface (français), à traduire plus tard
└── tests/
    └── PhotoDeepView.Core.Tests/  Tests unitaires du noyau
```

Le noyau ne dépend pas de l'interface. On peut donc ajouter plus tard un outil en ligne de commande ou une API sans toucher à la logique.

## 3. Traitement d'une photo

```
Scan du dossier ──► pour chaque fichier image :
   1. Fichier déjà décrit et inchangé (taille + date) ?  ──► oui : mise à jour du lien Lightroom, fin
   2. Empreinte SHA-256
   2b. Analyse couleur / noir et blanc / viré (aussi pour les photos déjà décrites qui ne l'ont pas encore)
   3. Métadonnées (MetadataExtractor) ──► table metadata + champs résumés
   3b. Fiche modifiée par l'utilisateur ? ──► on garde ses champs et sa description
   4. Même empreinte déjà décrite ailleurs ? ──► oui : on recopie la description
   5. Sinon : préparation de l'image ──► modèle vision ──► description
   6. Recherche dans l'index Lightroom ──► table lightroom_refs
```

Chaque étape enregistre un **statut** (`Discovered`, `MetadataExtracted`, `Described`, `Failed`). Relancer le traitement reprend donc là où il s'est arrêté.

**Évolution prévue :** l'IA est l'étape la plus lente (quelques secondes par photo). Une prochaine version séparera le traitement en deux files avec `System.Threading.Channels` : scan et métadonnées en parallèle d'un côté, appels IA de l'autre, avec un nombre d'appels simultanés réglable selon le serveur.

## 4. Base de données

Fichier par défaut : `photodeepview.db`, dans le dossier des données de l'application (`~/Library/Application Support/PhotoDeepView` sur Mac, `%LOCALAPPDATA%\PhotoDeepView` sous Windows). L'utilisateur peut créer ou ouvrir d'autres bases depuis le menu Fichier ; le chemin de la base ouverte et la liste des bases récentes sont dans les réglages.

Chaque base porte une signature dans son en-tête SQLite (`PRAGMA application_id` = « PDVB »). Avant toute écriture, le logiciel vérifie qu'un fichier est vide ou est bien une base PhotoDeepView : un autre fichier SQLite (catalogue Lightroom…) est refusé sans être modifié.

| Table | Contenu |
|---|---|
| `photos` | Une ligne par fichier : chemin (unique), SHA-256, taille, date de modification, date de prise de vue, appareil, GPS, description, langue, modèle, statut, `user_edited` (fiche modifiée à la main), `color_mode` (0 non analysée, 1 couleur, 2 noir et blanc, 3 viré), et l'inventaire des éléments visibles : `elements` (texte « Catégorie : a, b », une ligne par catégorie), `elements_model`, `elements_utc`, `elements_edited` (corrigé à la main), `elements_updated` (repère d'écriture). |
| `metadata` | Toutes les balises brutes : groupe, nom, valeur. |
| `lightroom_refs` | Lien photo ↔ catalogue : chemin du `.lrcat`, identifiant Lightroom, chemin vu par Lightroom, `match_kind` (0 même fichier, 1 même nom + même date, 2 même nom seulement). |
| `exclusions` | Fichiers à ne plus indexer (chemin, sans tenir compte de la casse), ignorés par l'indexation. |
| `annotations` | Réponses du chat validées par l'utilisateur : photo, intitulé, consigne, réponse, modèle, date. |
| `photos_fts`, `annotations_fts` | Index plein texte FTS5, accents ignorés, tenus à jour par des déclencheurs. `photos_fts` a trois colonnes : `description`, `path`, `elements` (filtre de colonne `elements : (…)` pour l'inventaire seul). La recherche interroge les deux tables. |

La version du schéma est dans `PRAGMA user_version` (actuellement 10 : la version 6 ajoute `description_prompt` et `described_utc` à `photos`, la version 7 la table `embeddings`, la version 8 `embeddings.keywords_vector`, la version 9 `embeddings.subject_vector`, la version 10 les colonnes `elements*` et recrée `photos_fts` avec la colonne `elements`). Chaque version a sa migration (`MigrateTo1`, `MigrateTo2`…), appliquée à l'ouverture de la base. Avant toute migration d'une base existante, une copie complète est faite à côté d'elle (`<base>.v<ancienne version>.bak`, API de sauvegarde SQLite, jamais écrasée).

## 5. Modèle vision

- **Ollama** : `POST {serveur}/api/chat`, image en base64 dans `images`, `stream: false`.
- **Compatible OpenAI** (LM Studio, etc.) : `POST {serveur}/v1/chat/completions`, image en `data:image/jpeg;base64,…` dans un bloc `image_url`.
- La consigne demande 3 à 5 phrases (sujet, personnes, lieu, moment, ambiance) puis une ligne de mots-clés, sans rien inventer. Elle est écrite en français pour le français, et en anglais avec la langue cible pour les autres langues.
- Ports par défaut : Ollama `11434`, LM Studio `1234`. Pour un serveur sur un autre ordinateur, il doit écouter sur le réseau (pour Ollama : `OLLAMA_HOST=0.0.0.0`).

**Préparation de l'image** (`MagickImagePreparer`) : tout part en JPEG qualité 85, orientation EXIF appliquée, réduit à `VisionSettings.ImageMaxSide` pixels de côté long (1 536 par défaut, borné de 512 à 4 096 par `EffectiveImageMaxSide`). La vignette de la liste n'est jamais envoyée.

- **RAW** (`EmbeddedJpegExtractor`) : presque tous les boîtiers (Canon CR2/CR3, Nikon NEF, Sony ARW, Fujifilm RAF, DNG…) enregistrent un aperçu JPEG pleine taille dans le fichier. On parcourt le fichier à la recherche des débuts de JPEG, on suit leur structure jusqu'à la fin, et on garde le plus grand. Les données RAW compressées en « JPEG sans perte » sont écartées. Si aucun aperçu d'au moins 1 000 pixels n'existe, Magick.NET développe le RAW avec LibRaw (plus lent). Comme l'aperçu n'a souvent pas sa propre orientation, on reprend celle du RAW.
- **HEIC/HEIF, TIFF** : décodés par Magick.NET.
- **JPEG, PNG, WebP** : simplement réduits.

## 5 bis. Recherche en langage naturel

- `Search/EmbeddingClient` : embeddings via le même serveur que le modèle vision (Ollama `POST /api/embed`, ou `POST /v1/embeddings` pour les API compatibles OpenAI). Réglages `AppSettings.Embedding` (`EmbeddingSettings` : même serveur que le modèle vision ou serveur propre, modèle ; vide = désactivé). `EmbeddingServerProbe` liste tous les modèles du serveur (LM Studio 0.4+ : `GET /api/v1/models`, types `llm`/`embedding` ; sinon `GET /api/v0/models`), ceux typés `embeddings` ou au nom évocateur en tête (LM Studio type « llm » certaines versions MLX de bge-m3), et teste le modèle choisi. La liste est modifiable : on peut taper un nom exact. Si LM Studio répond « No models loaded » (chargement Just-In-Time désactivé), `LmStudioLoader` envoie `POST /api/v1/models/load` avec `{"model": …}` puis réessaie une fois (pas pour Ollama). Préfixes « search_query: / search_document: » (nomic) ou « query: / passage: » (e5) ajoutés automatiquement.
- Texte indexé (`SemanticText`) : description puis réponses enregistrées du chat. Son empreinte (SHA-256 du modèle et du texte) dit si l'embedding est à refaire : fiche modifiée ou autre modèle.
- Table `embeddings` (une ligne par photo, vecteur float32 normalisé en BLOB, supprimée avec la photo). `EmbeddingIndexer` calcule par lots de 16 les embeddings manquants ou périmés : après chaque indexation, avant chaque recherche, ou depuis le menu Fichier.
- `SemanticSearch` : similarité cosinus en force brute en mémoire (suffisant pour quelques dizaines de milliers de photos). Chaque fiche a deux vecteurs (base v8) : le texte entier et la ligne « Mots-clés » seule ; la similarité est leur moyenne. S'y ajoutent les mots-clés FTS5 en OU, chaque mot sous ses formes accordées (`FrenchStopWords.Forms` : nu, nue, nus, nues), et les expressions (FTS5 `NEAR` sur les racines, mots consécutifs). Les trois classements sont fusionnés par Reciprocal Rank Fusion pondérée (k = 60 ; sens 1, mots 0,7, expressions 2). Une photo dont la similarité est à plus de 0,12 de la meilleure est écartée, sauf expression exacte. 50 photos au plus. La liste affiche la similarité en pourcentage.
- Avant la recherche : `FrenchStopWords.StripRequest` retire la formule de demande (« je cherche une photo de… ») ; `FrenchLexicon` garde entières les expressions (« gros plan », « premier plan »…) et ajoute quelques synonymes (visage ↔ portrait…) à la partie mots-clés. Les mots-clés sont classés par nombre de critères remplis (`PhotoDatabase.KeywordCoverage` : une requête FTS5 par critère, puis BM25), et seules les photos qui remplissent autant de critères que la meilleure comptent comme « correspondant aux mots-clés ». Le prompt de description demande le cadrage. La pertinence affichée est le score de fusion rapporté au premier résultat (100 %), donc toujours dans l'ordre de la liste.
- `AiReranker` (option `RerankWithAi`) : le modèle vision, en texte seul, relit les 25 premiers résultats et renvoie un tableau JSON des numéros pertinents, dans l'ordre (bloc `<think>` ignoré). Ces photos passent en tête, marquées « ✓ IA ».
- `EmbeddingServerProbe.LooksMultilingual` : avertit quand le modèle choisi semble surtout anglophone.
- Jeu d'évaluation en français dans les tests (`French_evaluation_set_puts_the_expected_photo_first`), dont le cas « une femme nu ».

- `Search/CriteriaCheck` : après la fusion, vérifie dans le texte de chaque candidat (`PhotoDatabase.GetSearchText`) les critères de la question, sans accents, en ignorant les tournures trompeuses (« pieds nus » pour « nu »). Un candidat qui contredit un critère absent (« vêtue » pour « nue ») est écarté. S'il existe des photos qui remplissent tous les critères, elles passent en tête et les autres ne restent que si leur similarité est à moins de 0,04 de la meilleure.

- Sujet principal : les descriptions ont une ligne « Sujet principal : » (prompt par défaut, ajoutée aux prompts personnalisés). `SemanticText.SubjectOf` la lit, ou prend le début de la première phrase, coupé à la première virgule ou au premier complément de décor (« sous », « vers », « devant »…). Quand des candidats ont le sujet demandé, les autres sont écartés si le plan vient de l'IA (sujet identifié), sinon leur score est multiplié par 0,5. Troisième vecteur `subject_vector` (schéma v9) ; similarité = moitié texte (texte entier + mots-clés), moitié sujet. Côté mots, `SubjectMatch` (tous les critères dans le sujet) classe après « tous les critères » et avant le score.
- `QueryInterpreter` (option, par défaut) : le modèle vision, en texte seul, transforme la demande en `QueryPlan` JSON (sujet, critères, exclusions, cadrage, reformulation). Repli sur `QueryPlan.FromRules`. Plans gardés en mémoire pendant la session. Exclusions cherchées dans le sujet et les mots-clés.
- `VisualReranker` (option) : une question OUI/NON au modèle vision, avec l'image, pour chacune des 12 meilleures photos ; validées en tête (✓ image), écartées en fin (✗ image).
- Curseur de précision (5 crans) : `SemanticSearch.SearchAllAsync` renvoie tous les candidats (jusqu'à 100, sans coupure de similarité), chacun avec `MaxPrecision`. Large ; Équilibrée ; Précise = tous les critères dans le sujet (ligne Sujet ou début de la 1re phrase) ou la ligne de mots-clés ; Très précise = critères dans le sujet ou la première moitié des mots-clés ; Validée par l'IA = photos de Précise relues par `AiReranker` par lots de 25, seules les validées restent. `Filter` filtre sans recalcul ; l'app garde la dernière recherche et l'avis de l'IA (`LastSearch`). `AppSettings.SearchPrecision` mémorise le cran.

## 5 ter. Analyse détaillée du contenu

- `Content/ContentAnalyzer` : consigne JSON (clés `personnes`, `corps`, `vetements`, `animaux`, `objets`, `nature`, `lieu`, `vehicules`, `autres` ; listes de mots courts, nudité nommée de façon neutre). `ParseAnswer` ignore les blocs `<think>` et les clôtures Markdown, accepte une chaîne seule et les clés inconnues, met en minuscules, dédoublonne, 30 éléments au plus par catégorie.
- Réponse contrainte (`ContentAnalyzer.Options`, `ChatOptions`) : 700 jetons au plus, température 0,1, `repeat_penalty` 1,15, schéma JSON (12 éléments au plus par catégorie). Compatible OpenAI : `max_tokens`, `temperature`, `repeat_penalty`, `response_format` `json_schema`, renvoyé sans schéma si le serveur répond 400. Ollama : `options.num_predict`, `temperature`, `repeat_penalty`, et `format` pour le schéma. Un JSON coupé est lu liste par liste. Réponse illisible ou essais épuisés : `elements_error` (schéma v11), photo exclue de `IdsWithoutElements()` sauf `includeFailed`.
- `Content/PhotoElements` : `Format` / `Parse` du texte modifiable (une ligne par catégorie ; ligne sans « : » → « Autres »).
- Concurrence : `PhotoDatabase.SetAiElements` n'écrit que si `elements_updated` n'a pas changé depuis la lecture et si l'inventaire n'est pas corrigé à la main (sauf confirmation). `SetElementsByUser` pose `elements_edited = 1`.
- Lancement : sélection (menu contextuel « Analyse par l'IA »), toute la base (`IdsWithoutElements`, donc reprise après arrêt), ou pendant l'indexation (`IndexingPipeline.AnalyzeContent`, réglage `AnalyzeContentDuringIndexing`, avec l'image déjà préparée pour la description). Tâche de fond avec `PauseController` et annulation.
- Recherche : `GetSearchText` et `GetSearchableTexts` ajoutent une ligne « Éléments visibles : … » (`SemanticText.WithElements`), donc les embeddings sont recalculés quand l'inventaire change (`SemanticText` v5) ; `ElementsOf` rejoint la ligne de mots-clés pour le vecteur `keywords_vector` et les « essentiels » du curseur de précision. `PhotoDatabase.ElementRanking` (FTS5 sur la seule colonne `elements`, classé par nombre de critères) entre dans la fusion RRF avec le poids 1,5. Un élément de l'inventaire ne compte comme sujet que si aucune photo n'a le critère dans son sujet ou ses premiers mots-clés (« seins » oui, « ciel » non quand il existe des photos du ciel). Synonymes `FrenchLexicon` : sein/poitrine/buste, yeux/regard/œil, passant/piéton/promeneur, nu/nudité/dénudé.

## 5 quater. Tâches de fond

- `Background/BatchRunner` : déroule une tâche photo par photo (analyse détaillée, nouvelle description) avec `PauseController`. Seul le jeton d'arrêt de l'utilisateur l'interrompt : une `OperationCanceledException` sans ce jeton (délai du client HTTP dépassé), une erreur HTTP ou une base occupée entraînent une attente (10 s, 30 s, 1 min, puis 2 min) et un nouvel essai, trois au plus par photo, puis la photo est comptée en échec et la tâche continue. `IndexingPipeline` distingue aussi le délai dépassé de l'arrêt.
- `Background/ModelGate` et `PrioritizedVisionClient` : les demandes de l'utilisateur (recherche, chat ; `VisionClientFactory.CreateInteractive`) passent avant les tâches de fond (`CreateBackground`), qui attendent qu'aucune demande ne soit en cours avant d'envoyer la photo suivante.
- Plusieurs serveurs (v0.2) : `AppSettings.ExtraVisionServers` (`VisionServer.Apply` reprend langue, prompts et taille d'image du principal) ; `BackgroundVisionServers` = principal + supplémentaires activés. Un travailleur par serveur, chacun avec sa propre connexion SQLite (WAL) : `IndexingPipeline.RunParallelAsync` (chemins distribués au fil de l'eau, compteur `Interlocked`) et `BatchRunner.RunAsync` à plusieurs travailleurs. `ModelGate.InteractiveChanged` alimente l'état « en attente » du bandeau ; la recherche en langage naturel tient la priorité du début à la fin.
- Plusieurs dossiers (v0.2) : `AppSettings.PhotoFolders` (`PhotoFolderSetting` : chemin, sous-dossiers), repli sur l'ancien `PhotoFolder` ; `PhotoScanner.ScanAll` dédoublonne et ignore les dossiers introuvables.
- L'app affiche un bandeau (nom, progression n / total, photo en cours, attente éventuelle, Pause et Arrêter) tant que `IsRunning`.

## 5 quinquies. Collections et surveillance (v0.3)

- Table `collections` (schéma v12) : nom unique sans casse, texte, langage naturel, cran de précision. Ouvrir une collection refait la recherche.
- `Scanning/FolderWatcher` : un `FileSystemWatcher` par dossier (sous-dossiers selon l'option), formats pris en charge seulement, fichiers cachés ignorés ; lots signalés après 10 s de calme. L'app les indexe avec `RunIndexingAsync`, ou après la tâche en cours.

## 5 sexies. Doublons et photos similaires (v0.4)

- `Duplicates/VisualFingerprint` : dHash 64 bits dans les deux sens depuis le schéma v15 (32 bits « plus clair que la case de droite » sur 5 × 8, 32 bits « plus clair que la case du dessous » sur 8 × 5 ; le seul sens horizontal confondait les ciels et dégradés). La migration v15 efface les anciennes empreintes, recalculées par le bouton de la fenêtre ou à la réindexation et netteté (variance du laplacien), à partir d'une version en niveaux de gris de 256 px (`VisualFingerprinter`, Magick.NET ; RAW : aperçu embarqué). Colonnes `phash` (INTEGER, bits du `ulong`) et `sharpness` (schéma v13), index sur `sha256`.
- `IndexingPipeline.Fingerprinter` : calcul pendant l'indexation (aussi pour les photos déjà indexées qui n'en ont pas). `MainViewModel.ComputeFingerprintsAsync` rattrape les photos plus anciennes, plusieurs travailleurs CPU avec `BatchRunner`.
- `Duplicates/DuplicateFinder` : union-find sur même SHA-256 ; distance de Hamming ≤ 7 (comparaison limitée aux photos qui partagent un octet au même rang : deux empreintes à 7 bits près en ont forcément un, principe des tiroirs) ; empreinte presque vide (≤ 3 bits, image unie) jamais comparée ; rafales = même appareil, prises consécutives à ≤ 3 s, distance ≤ 16. Photo suggérée : fiche la plus complète pour des identiques, sinon netteté puis taille.
- Aucune suppression de fichier : `MainViewModel.RemoveFromIndex` efface les fiches et ajoute les chemins aux exclusions.

## 5 septies. Personnes (v0.5)

- `Faces/FaceAnalyzer` : image préparée par Magick.NET (1280 px, orientation EXIF appliquée ; RAW : aperçu embarqué), puis ImageSharp. SCRFD trouve les visages et 5 points de repère (confiance ≥ 0,6, côté ≥ 36 px) ; ArcFace calcule une signature de 512 valeurs normalisée sur le visage aligné. Une instance partagée (modèles ~50 Mo en mémoire), inférence sous verrou ; `Shared` vaut null si ONNX Runtime ou les modèles manquent.
- Schéma v14 : `persons` (nom unique), `faces` (cadre en fraction de l'image, confiance, signature en BLOB float32, vignette JPEG 128 px, `person_id`, `ignored`), `face_rejections` (« ce n'est pas cette personne »), `photos.faces_utc`. `ReplaceFaces` garde nom, état ignoré et refus d'un visage qui recouvre l'ancien (IoU ≥ 0,5).
- `Faces/FaceClustering` : union-find sur les visages sans nom (cosinus ≥ 0,45) ; suggestions = meilleure ressemblance (≥ 0,40) avec un visage d'une personne nommée, sauf refus. Rien n'est nommé automatiquement.
- Recherche : `SearchCondition` inclut les photos dont une personne a un nom qui contient le mot (`pdv_fold`). `Faces/PersonQuery` repère les noms dans une recherche en langage naturel ; les résultats sont limités à leurs photos et le reste de la phrase est cherché normalement.
- Noms comparés aux accents et à la casse près (`pdv_fold`), car `COLLATE NOCASE` ne replie que l'ASCII.

## 5 octies. Export (v0.6) et fermeture

- `Export/ExportItem.Collect` : fiche, inventaire, personnes, références Lightroom, métadonnées, réponses du chat et collection de chaque photo, dans l'ordre de la liste.
- `Export/ExportFields` (1.1) : catalogue des attributs (clé stable, groupe, intitulé, valeur, texte long), préréglages, `Resolve` (clés inconnues ignorées, défaut si vide) et `Values` (attributs non vides). Le choix est mémorisé dans `AppSettings.ExportFields`.
- `Export/HtmlExporter` (1.1) : dossier neuf (`titre (n)`), `vignettes/` 480 px, `images/` 1600 px, `photos/NNNN.html`, `index.html` avec recherche JS en ligne ; CSS et JS intégrés, Content-Security-Policy qui interdit tout chargement externe, échappement HTML de chaque valeur.
- `Export/CsvExporter` : « ; », UTF-8 avec BOM, CRLF, guillemets RFC 4180 ; une cellule qui commence par `= + - @` (hors nombre) est préfixée d'une apostrophe pour qu'un tableur ne l'exécute pas comme une formule.
- `Export/ContactSheet` : vignettes Magick.NET 600 px, grille QuestPDF (A4, 2 à 6 colonnes), pied de page avec numéros.
- `Export/PhotoCopier` : `FileMode.CreateNew` (jamais d'écrasement), nom libre « (n) », date de modification conservée, annexes `.xmp`/`.aae` renommées comme la photo copiée.
- Fermeture : `MainWindow.OnClosing` (et `ShutdownRequested` pour Cmd+Q) appelle `MainViewModel.ShutdownAsync` : surveillance coupée, tâche annulée et attendue (20 s au plus), puis `PhotoDatabase.CloseAll` vide la réserve de connexions et fait `PRAGMA wal_checkpoint(TRUNCATE)` sur la seule base PhotoDeepView (application_id vérifié).
- Aucune connexion sortante à l'exécution : `OnnxTelemetry.Disable()` dès `Program.Main` (et avant tout chargement de modèle) place `ORT_DISABLE_TELEMETRY=1` dans l'environnement natif (`setenv` de la libc sous macOS/Linux, car `Environment.SetEnvironmentVariable` ne touche que la copie .NET) : sans cela, ONNX Runtime 1.32 met des événements « ProcessInfo » en file dans `~/Library/Application Support/Microsoft/DeveloperTools/.onnxruntime/onnxruntime.db` et les envoie à `mobile.events.data.microsoft.com`. `OrtEnv.DisableTelemetryEvents()` en plus pour Windows. Un test compte les événements de cette file avant et après une analyse ; crochet de télémétrie de Microsoft.Testing.Platform retiré du projet de tests. Vérifié avec `strace -e connect` sur les tests de visages et d'export.
- `Directory.Build.targets` : `RuntimeIdentifier` = celui du SDK de la machine (bibliothèques natives d'une seule plateforme, `bin` passe de 1,3 Go à 190 Mo).

## 5 nonies. Liste ou grille (v0.7)

- `Controls/VirtualizingWrapPanel` : `VirtualizingPanel` maison pour cases de taille identique (Avalonia 12 n'a pas de grille virtualisée). Seules les rangées visibles, plus une de marge, ont un conteneur ; `ScrollIntoView`, `ContainerFromIndex` et la navigation au clavier (`GetControl`) gardent la sélection et le clavier de la `ListBox`. Contrôle : 10 conteneurs pour 1 007 photos (outil de captures).
- Styles `ListBox#ResultsList` / `.grid` : modèle et panneau changés par la classe `grid` (liée à `MainViewModel.IsGridView`). `AppSettings.ResultsAsGrid` et `GridThumbnailSize` mémorisent le choix.
- Vignettes : `ThumbnailCache` de 192 px et second cache de 512 px (`LargeThumbnails`) dès que le zoom dépasse 192 ; `PhotoItemViewModel` remplace une petite vignette par une plus grande, jamais l'inverse.

## 5 decies. Modèles d'IA intégrés (2.12)

Le code est dans `src/PhotoDeepView.Core/Embedded`. `EmbeddedEngine` fait tourner llama.cpp dans l'application par LLamaSharp : modèle chargé à la première demande, une demande à la fois, déchargé après 10 minutes. `EmbeddedClients` le place derrière les mêmes interfaces que LM Studio et Ollama. `NativeRuntime` charge les bibliothèques à la première utilisation (Metal, Vulkan ou processeur). Comme le moteur vit dans l'application, la mémoire libre est contrôlée avant le chargement, et `CrashGuard` évite de recharger seul un modèle qui l'a fermée. `EmbeddedModelCatalog` fige la version et l'empreinte SHA-256 de chaque fichier ; `EmbeddedModelAdvisor` conseille un modèle ; `EmbeddedModelManager` et `ModelDownloader` gèrent le téléchargement, qui appartient à l'application et non à la fenêtre.

## 6. Couleur ou noir et blanc

`ColorAnalyzer` réduit l'image à 256 pixels, puis calcule pour chaque pixel sa chrominance (composantes Cb/Cr, c'est-à-dire l'écart à un gris de même luminosité). Les ombres et hautes lumières extrêmes sont ignorées.

- Moins de 1 % de pixels colorés : **noir et blanc** (le bruit de compression JPEG reste sous ce seuil).
- Pixels colorés tous de la même teinte (concentration de la teinte > 0,96) et chrominance moyenne modérée : **monochrome viré**.
- Sinon : **couleur**.

Limite connue : une photo couleur presque d'une seule teinte (coucher de soleil tout orange) peut être classée « virée ». L'utilisateur peut corriger dans la fiche.

## 7. Réglages, vignettes, traduction

- `SettingsStore` écrit `settings.json` dans le dossier des données (écriture dans un fichier temporaire puis renommage). Un fichier absent ou abîmé redonne les réglages par défaut.
- `VisionServerProbe` liste les modèles du serveur pour la liste déroulante : `GET /api/tags` (Ollama) ou `GET /v1/models` (compatible OpenAI).
- `ThumbnailCache` garde des vignettes JPEG de 192 pixels dans `thumbnails/`, nommées par l'empreinte SHA-256. Elles sont chargées en arrière-plan, deux à la fois au plus.
- Traduction (v1.2) : les textes de l'interface sont dans `Resources/Strings.resx` (français, langue neutre) et `Strings.en.resx` (assembly satellite `en/`). Les messages produits par le code (App et Core, exports compris) passent par `Core/Localization/L` : `L.T("texte français")` et `L.F("… {0}", …)`, le français servant de clé ; les traductions sont dans `English.cs`. `UiLanguage.Apply()` fixe la langue au démarrage (`AppSettings.UiLanguage` vide = langue du système : fr* → français, sinon anglais) ; `L.Use("en")` change la langue le temps d'un test. Les prompts, le lexique de recherche et les catégories d'éléments restent enregistrés en français (les catégories sont traduites à l'affichage par `PhotoElements.FormatForDisplay`). Ajouter une langue = un `Strings.xx.resx`, un dictionnaire comme `English.cs` et une entrée dans `AvailableUiLanguages`. `LocalizationTests` vérifie que chaque texte a sa traduction avec les mêmes trous `{n}`.
- v1.3 : `PhotoDatabase.GetStatistics()` (fichier `PhotoDatabase.Statistics.cs`, lecture seule) alimente `StatisticsWindow` ; `ViewerWindow` (visionneuse, diaporama) prépare chaque photo avec `MagickImagePreparer` à la taille de l'écran, garde en mémoire la photo affichée et ses voisines ; `Core/Updates/UpdateChecker` lit `api.github.com/repos/grmic/PhotoDeepView/releases` uniquement quand l'utilisateur choisit Aide › Rechercher une mise à jour (User-Agent générique, aucune donnée personnelle, n'ouvre que des pages de ce dépôt).
- v1.4 (recherche par image) : `Core/Similarity/ImageSignature` calcule depuis les pixels RVB (même image de 256 px que le dHash, dans `VisualFingerprinter`) une signature de 159 float32 : couleurs (4 classes de gris + 8 teintes × 2 saturations × 3 luminosités, racines carrées des fréquences pour qu'un produit scalaire donne le coefficient de Bhattacharyya), plan 8 × 8 des luminances centré-normé, rapport largeur/hauteur, histogramme de 16 tons + moyenne + écart-type, orientation (8 classes) et densité 4 × 4 des contours. `Compare` donne quatre ressemblances partielles, `Score` les pondère selon `SimilarityMode` (Ensemble, Composition, Lumière, Couleurs, Sujet) ; le sujet est le cosinus des embeddings des descriptions, ramené à 0–1 par (c − 0,35) / 0,55. Stockage : `photos.visual_signature` (BLOB, schéma v16), écrit par `SetFingerprint`. `SimilarPhotoFinder.Find` parcourt toutes les signatures (quelques millisecondes pour des dizaines de milliers de photos) et garde les 200 meilleures. Une image extérieure n'est que lue. Côté App : `MainViewModel.Similar.cs` (bandeau, mode, calcul des signatures manquantes), menu contextuel, Fichier › Chercher par image…, glisser-déposer sur la liste (`DragDrop.DropEvent`).
- v1.9 : suivi des ventes (`Core/Sales/` : `PrintRecord`, `SalesSummary`, `EditionCheck` pour les numéros vendus deux fois, hors taille ou épuisés ; `PhotoDatabase.Prints.cs`, table `print_records`, schéma v21) et traductions (`Core/Translation/DescriptionTranslator` : texte seul, sans image ; `PhotoDatabase.Translations.cs`, table `description_translations`, schéma v21, traductions corrigées à la main protégées, traduction périmée si la description d'origine a changé). Fenêtres `PrintsWindow`, `SalesWindow` et `TranslateWindow` ; la recherche et les exports (attributs « Tirages et ventes » et « Traductions de la description ») les utilisent.
- v1.8 : couleurs dominantes (`Core/ColorAnalysis/DominantColors.cs` : conversion sRGB vers Lab (D65), distance ΔE76 ; k-moyennes avec k = 8 sur 4096 pixels échantillonnés au plus de l'image de 256 px, groupes plus proches que ΔE 12 fusionnés, parts d'au moins 3 %, 6 couleurs au plus, stockées sous la forme « RRGGBB:part;… » dans `photos.dominant_colors`, schéma v20 ; calculées par `VisualFingerprinter` avec la signature, et `IdsWithoutFingerprint` / `HasFingerprint` en tiennent compte). `ColorSearch` : score = somme des parts pondérées de 1 sous ΔE 8, décroissant jusqu'à 0 à ΔE 28 ; palette de 16 couleurs. Frise (`Core/Timeline/TimelineBuilder` : niveaux Years / Months / Days, heure de l'appareil via `DateTimeOffset.DateTime`, périodes vides conservées, `PhotosIn` ; `PhotoDatabase.GetTakenDates`). Fenêtres `ColorSearchWindow` et `TimelineWindow`, pastilles de la fiche (`ColorSwatch`) ; `ShowPhotos` accepte des badges de score. CI : les demandes de fusion se construisent et se testent sur Windows seulement ; après la fusion dans `main`, Windows et macOS (le travail macOS est en `continue-on-error`, jamais bloquant) ; `concurrency` annule les exécutions périmées.
- v1.7 : textes de publication (`Core/Publishing/PublishingTexts.cs` : `PublishKinds` légende / réseaux / alt ; `PublishingTextWriter` construit le prompt avec description, mots-clés, personnes, date et lieu, demande un JSON `legende` / `reseaux` / `alt` ; `CleanAlt` limite le texte alternatif à 250 caractères). `PhotoDatabase.Publishing.cs` : schéma v19, table `publish_texts` (clé primaire `photo_id` + `kind` + `language`) ; un texte vide supprime la ligne. `ExportFields` : groupe Publication, et `HtmlExporter` utilise le texte alternatif comme `alt` des images. Ordre d'exposition (`Core/Series/ExhibitionOrder.cs` : `VisualFlow` par plus proche voisin glouton sur `ImageSignature.Score` (Overall) ; `AskAsync` n'envoie que du texte, 60 photos au plus ; `Parse` garde chaque photo une seule fois et ajoute à la fin celles que le modèle a oubliées). Fenêtres `PublishTextsWindow` et `ExhibitionOrderWindow` non modales ; `AppSettings` : `PublishLanguage`, `PublishInstructions`, `ExhibitionInstructions`.
- v1.6 : thésaurus (`PhotoDatabase.Keywords.cs`, schéma v18 : `keywords` arborescent par `parent_id`, nom unique NOCASE par niveau, `pinned` pour les mots-clés créés à la main ; `photo_keywords` avec `source` 0 description, 1 métadonnées, 2 Lightroom, 3 utilisateur ; `keyword_aliases` retient renommages, fusions et rangements, `keyword_id` NULL = écarté). `SyncKeywords` recalcule les sources 0 et 1 (métadonnées d'abord, puis descriptions via `Core/Keywords/KeywordParser`) et élague les mots-clés vides. `LightroomCatalogReader.ReadKeywords` lit `AgLibraryKeyword`/`AgLibraryKeywordImage` en lecture seule. La recherche par mots-clés suit les descendants par CTE récursive. Disques externes : `Core/Files/VolumeInfo` (racine d'un volume externe : lettre autre que le système, `\\serveur\partage`, `/Volumes`, `/media`, `/run/media`, `/mnt`) et `FileChecker` (en ligne / hors ligne / introuvable, fichiers déplacés retrouvés par nom + taille puis SHA-256) ; `RelinkPhoto` ne change que le chemin. Aperçus hors ligne de 1600 px dans `previews/` (`OfflineImages`), calculés après chaque tâche pour les photos de volumes externes ; `FilesCheckWindow` et `KeywordsWindow` non modales.
- v1.5 : séries (`PhotoDatabase.Series.cs`, schéma v17 : `series` nom unique NOCASE + note, `series_photos` avec `position`, suppression en cascade avec la photo). `Core/Series/SessionSuggester` découpe les photos datées en séances (écart > 2 h ou > 3 km entre photos GPS consécutives, haversine), au moins 4 photos, nom = date + dossier « parlant » ou personnes nommées ; fenêtre `SeriesWindow` (non modale). Sauvegarde et transfert : `Core/Backup/DatabaseArchive` écrit un zip `.pdvarchive` (`PhotoDeepView.db` copié par l'API de sauvegarde SQLite + `manifest.json` : version, schéma, plateforme, dossiers racine calculés par `PathRemapper.FindRoots` à partir des dossiers de photos puis des dossiers communs). Import : extraction dans un fichier temporaire à côté de la destination, migration éventuelle, `RemapPaths` (photos, exclusions, `lightroom_refs.catalog_path`, `UPDATE OR IGNORE`), copie de sécurité de la base remplacée, `CloseAll` puis suppression de ses `-wal`/`-shm` avant `File.Move`. `ImportArchiveWindow` demande les nouveaux dossiers et la destination.
- v2.6 (schéma v26) : `Search/TechnicalInfo` (valeurs EXIF normalisées, orientation appliquée, note et étiquette XMP) dans la table `photo_tech`, écrite par `ReplaceMetadata` et remplie à la migration depuis `metadata` ; `Search/TechnicalFilter` (critères de la recherche avancée, `ToSql`, `Extract` pour les critères écrits dans la saisie, JSON dans `collections.tech_filter`). `Files/FileState.Moved` et colonnes `photos.file_state`, `file_checked_utc`, `moved_to` (`PhotoDatabase.FileStates.cs`). Corbeille : table `trash` (instantané JSON de la ligne `photos` et de ses tables liées, blobs en base64, restauré colonne par colonne avec le même identifiant si possible ; `PhotoDatabase.Trash.cs`). Travail humain : `Backup/HumanWork` (format JSON, `HumanWorkFile.Parse` refuse un autre format ou une version plus récente), `PhotoDatabase.HumanWork.cs` (export, correspondance empreinte → chemin → nom + taille, réapplication sans effacement, noms de visages en attente dans `pending_faces`, posés par `ReplaceFaces`), `Backup/HumanWorkBackup` (un fichier par jour s'il a changé, écriture via fichier temporaire). Priorités : `Background/DescriptionPriority` (`PriorityRule`, `PriorityQueue`, `Order`) et `PhotoDatabase.Priority.cs` (`IdsMatching(PriorityRule)`).
- v2.7 (schéma v27) : `Search/Filters` : `FilterVocabulary` (mots par langue → identifiants neutres, anglais en repli), `FilterQuery` (analyseur à descente récursive vers un arbre, limites, forme neutre `ToNeutral`/`Localize`), `FilterField` (liste fermée champ → expression SQL, valeurs typées passées en paramètres), `FilterSuggester` (saisie assistée). `PhotoDatabase.Filter.cs` compile l'arbre et l'exécute sur une connexion `Mode=ReadOnly`, `query_only`, `trusted_schema=OFF`, avec interruption après 5 s (`sqlite3_interrupt`). Requêtes enregistrées : table `saved_queries` (`PhotoDatabase.SavedQueries.cs`), dans `HumanWorkFile.SavedQueries`, revalidées au chargement ; `PriorityRule.Query`. Emplacements : `Backup/LocationMapping` (aperçu sans écriture), `PathRemapper.MapWithRule`, `AppSettings.LocationMappings` ; `FileChecker.FindMovedAsync` en trois étapes (nom+taille+date EXIF, date+dHash ≤ 6, taille+SHA-256).
- v2.8 (schéma v28) : `Comparison/WordDiff` (plus longue sous-suite commune sur les mots, ponctuation séparée, plafond 3000 mots), `Comparison/DescriptionProposer` (le modèle actuel rédige une proposition, jamais écrite dans `photos`). `PhotoDatabase.Proposals.cs` : `description_proposals` (une par photo, avec l'état de la description au moment de la proposition pour détecter les propositions dépassées), `AcceptProposals` (fiches `user_edited` seulement avec accord explicite, ancienne description dans `description_history`, 5 par photo), `RevertBatch` (seulement si `updated_utc` n'a pas changé depuis). Champs de filtre `model` et `proposal`.
- v2.9 : `Backup/ArchiveCrypto` (AES-256-GCM par blocs de 1 Mio, nonce = préfixe aléatoire ‖ numéro, données associées = en-tête ‖ numéro ‖ dernier bloc ; PBKDF2-SHA-256 600 000 itérations ; signature `PDVENC01`). `DatabaseArchive.ExportSharedAsync` (copie → `KeepOnlyPhotos` → `Anonymize` → `RebuildFullText` → `VACUUM INTO` → zip avec `previews/<sha>.jpg` nettoyés par `CleanPreview` → chiffrement), `ExtractPreviews` (noms, tailles et signature JPEG vérifiés). `PhotoDatabase.Anonymize.cs` (pseudonymes par expressions régulières, requêtes réécrites par `FilterQuery.MapText`, chemins en deux passes). `FaceClustering.Similarity` vaut 0 pour une empreinte absente.
- v2.13 (schéma v34) : clic droit « Analyse par l'IA ». `Background/AnalysisPlan.cs` (`AnalysisState`, `AnalysisModelChoice.Build` : un choix par modèle réglé, les serveurs au même modèle ensemble ; `AnalysisPlan.Select` : tout, ou seulement ce qui manque ou vient d'un autre modèle). `MainViewModel.RunAnalysisAsync` enchaîne descriptions puis inventaires sous un même lot d'historique. `PhotoDatabase.Versions.cs` : table `elements_history` (comme `description_history`, 5 par photo) et `RestorePreviousVersions`, qui échange la version en place et la dernière gardée.
- `Core/Platform/FileLauncher` ouvre un fichier (application par défaut) ou l'affiche dans son dossier : `open` / `open -R` sur macOS, `explorer.exe /select,` sur Windows, `xdg-open` ailleurs ; arguments passés sans shell.

## 8. Chat

- `PhotoChatSession` garde l'historique d'une conversation au sujet d'une photo. L'image est préparée une seule fois et jointe au premier message ; les messages suivants ne renvoient que le texte, et le modèle reçoit tout l'historique à chaque question.
- Un nom de fichier cité dans le message (« IMG3456.jpg ») est reconnu et la photo correspondante est cherchée dans la base (`FindByFileName`, casse ignorée). S'il y en a plusieurs, l'utilisateur choisit.
- La réponse n'est écrite dans la base (`annotations`) que lorsque l'utilisateur clique « Enregistrer dans la base », après avoir pu la corriger et lui donner un intitulé.
- Questions hors sujet : un message système (`PhotoChatSession.SystemPrompt`) présente le modèle comme l'assistant photo et lui demande de commencer par `[HORS_SUJET]` une réponse à une question sans rapport avec la photo ni la photographie. Pas d'appel préalable. `ChatAnswer.Parse` repère le marqueur en tête (gras, `<think>` et variantes tolérés) ; la question et la réponse sont alors retirées de l'historique et jamais proposées à l'enregistrement.
- Prompts modifiables (Paramètres › Prompts) : `VisionSettings.DescriptionPrompt` et `ChatPrompt` (null = par défaut). `PromptBuilder.Build(langue, perso)` complète un prompt personnalisé par le cadrage et la ligne « Mots-clés : » s'il ne les demande pas ; le prompt envoyé est enregistré dans la fiche. `PhotoChatSession.BuildSystemPrompt` ajoute toujours `OffTopicRule` au prompt du chat.
- `PhotoRedescriber` (menu contextuel « Analyse par l'IA › Description ») rédige ou refait la description d'une photo indexée avec le prompt actuel. Une fiche `user_edited` n'est remplacée que sur demande explicite (« Remplacer aussi ce qui a été corrigé à la main ») et reste marquée comme modifiée, pour garder ses autres corrections.
- Écriture des descriptions IA (indexation et redescription) : `PhotoDatabase.SetAiDescription` ne met à jour que les colonnes de description, et seulement si `updated_utc` n'a pas changé depuis la lecture (`GetUpdatedStamp`) : une modification de l'utilisateur pendant la réponse du modèle n'est jamais écrasée.

## 9. Lightroom Classic

Requête utilisée (lecture seule) :

```sql
SELECT f.id_local, r.absolutePath, fo.pathFromRoot, f.idx_filename
FROM AgLibraryFile f
JOIN AgLibraryFolder fo ON fo.id_local = f.folder
JOIN AgLibraryRootFolder r ON r.id_local = fo.rootFolder
```

Chemin complet = `absolutePath` + `pathFromRoot` + `idx_filename`. Quand elles existent, la requête lit aussi la date de prise de vue (`Adobe_images.captureTime`) et l'appareil (`AgHarvestedExifMetadata` → `AgInternedExifCameraModel`), pour la correspondance par le nom (`LightroomIndex.NameKey` + date à ±2 s + appareil).

- Lightroom ouvert verrouille le catalogue : en cas d'erreur `SQLITE_BUSY`, le logiciel copie le `.lrcat` (et son `-wal`) dans un dossier temporaire et lit la copie.
- Tous les catalogues sont chargés dans un index en mémoire (chemin normalisé ➜ références), ce qui permet une recherche instantanée pour chaque photo.
- Normalisation : `/` partout, minuscules, accents en forme Unicode composée (macOS stocke parfois les noms en forme décomposée), puis correspondances de préfixes définies par l'utilisateur.
- Les copies virtuelles Lightroom pointent vers le même fichier : elles donnent une seule référence par fichier.

## 10. Tests et intégration continue

- `dotnet test` lance les tests du noyau (41 tests) : scan, extraction de l'aperçu RAW, conversion et orientation, analyse couleur / noir et blanc / viré, vignettes, réglages, liste des modèles, création et ouverture de bases (refus des fichiers étrangers), base de données, réponses enregistrées et recherche, modifications de l'utilisateur protégées, lecture d'un mini-catalogue Lightroom, normalisation des chemins Mac/Windows, format des requêtes Ollama et OpenAI (serveur simulé), conversation en plusieurs messages, pipeline complet.
- GitHub Actions compile et teste sur **macOS (Apple Silicon)** et **Windows** à chaque push.
- Publication (v1.2) : `.github/workflows/release.yml` se déclenche sur une étiquette `v*`. Windows : `dotnet publish -r win-x64` en un seul fichier autonome ; macOS : `osx-arm64` empaqueté en `PhotoDeepView.app` (`packaging/macos/Info.plist`, icône `.icns`, signature ad hoc), zippé avec `ditto`. Chaque binaire passe `PhotoDeepView --self-test` (`App/SelfTest.cs` : Magick.NET, SQLite, QuestPDF, modèles ONNX des visages) avant la création de la Release avec `packaging/release-notes.md`. Une étiquette contenant « - » donne une préversion.

## 11. Prochaines étapes (après la 1.0)

1. Signature payante : `.app` notarisée (compte Apple Developer) et certificat de signature Windows pour éviter les avertissements au premier lancement.
2. Filtres de recherche : couleur / noir et blanc, date, appareil, lieu, catalogue, personne.
3. Réponses du chat en continu (affichage mot à mot) et modèles de consignes réutilisables.
4. Essais à grande échelle sur la photothèque réelle (RAW Fujifilm, HEIC), temps par photo et réglages par défaut.
