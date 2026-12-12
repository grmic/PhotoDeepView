# PhotoDeepView : architecture

_Version 0.1, 12 décembre 2026._

## 1. Choix techniques

| Sujet | Choix | Pourquoi |
|---|---|---|
| Langage et runtime | **C# / .NET 10** (LTS, support jusqu'en novembre 2028) | Natif sur Apple Silicon et Windows. .NET 11 est sorti mais n'est supporté que 18 mois. |
| Interface | **Avalonia UI 12**, MVVM avec CommunityToolkit.Mvvm | Rendu identique sur macOS et Windows, plus mûr que MAUI sur Mac. |
| Base de données | **SQLite** via Microsoft.Data.Sqlite, **FTS5** pour la recherche | Un fichier, aucun serveur. FTS5 est inclus dans le SQLite fourni. |
| Métadonnées | **MetadataExtractor** | Lit EXIF, IPTC, XMP, GPS, ICC et les notes des fabricants dans JPEG, HEIC, PNG, TIFF et la plupart des RAW. |
| IA vision | Client HTTP maison pour **Ollama** et l'**API compatible OpenAI** | Deux formats d'appel couvrent Ollama, LM Studio, llama.cpp, vLLM, LocalAI. |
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
│   │   ├── Imaging/               Préparation de l'image pour l'IA (conversion, réduction)
│   │   ├── Vision/                Clients Ollama / compatible OpenAI, consigne (prompt)
│   │   ├── Lightroom/             Lecture des .lrcat, normalisation des chemins, index
│   │   ├── Storage/               Base SQLite et recherche FTS5
│   │   └── IndexingPipeline.cs    Enchaînement des étapes
│   └── PhotoDeepView.App/         Interface Avalonia (vues + modèles de vue)
└── tests/
    └── PhotoDeepView.Core.Tests/  Tests unitaires du noyau
```

Le noyau ne dépend pas de l'interface. On peut donc ajouter plus tard un outil en ligne de commande ou une API sans toucher à la logique.

## 3. Traitement d'une photo

```
Scan du dossier ──► pour chaque fichier image :
   1. Fichier déjà décrit et inchangé (taille + date) ?  ──► oui : mise à jour du lien Lightroom, fin
   2. Empreinte SHA-256
   3. Métadonnées (MetadataExtractor) ──► table metadata + champs résumés
   4. Même empreinte déjà décrite ailleurs ? ──► oui : on recopie la description
   5. Sinon : préparation de l'image ──► modèle vision ──► description
   6. Recherche dans l'index Lightroom ──► table lightroom_refs
```

Chaque étape enregistre un **statut** (`Discovered`, `MetadataExtracted`, `Described`, `Failed`). Relancer le traitement reprend donc là où il s'est arrêté.

**Évolution prévue :** l'IA est l'étape la plus lente (quelques secondes par photo). Une prochaine version séparera le traitement en deux files avec `System.Threading.Channels` : scan et métadonnées en parallèle d'un côté, appels IA de l'autre, avec un nombre d'appels simultanés réglable selon le serveur.

## 4. Base de données

Fichier : `photodeepview.db`, dans le dossier des données de l'application (`~/Library/Application Support/PhotoDeepView` sur Mac, `%LOCALAPPDATA%\PhotoDeepView` sous Windows).

| Table | Contenu |
|---|---|
| `photos` | Une ligne par fichier : chemin (unique), SHA-256, taille, date de modification, date de prise de vue, appareil, GPS, description, langue, modèle, statut. |
| `metadata` | Toutes les balises brutes : groupe, nom, valeur. |
| `lightroom_refs` | Lien photo ↔ catalogue : chemin du `.lrcat`, identifiant Lightroom, chemin vu par Lightroom. |
| `photos_fts` | Index plein texte FTS5 (description + chemin), accents ignorés, tenu à jour par des déclencheurs. |

La version du schéma est dans `PRAGMA user_version`, pour gérer les migrations.

## 5. Modèle vision

- **Ollama** : `POST {serveur}/api/chat`, image en base64 dans `images`, `stream: false`.
- **Compatible OpenAI** (LM Studio, etc.) : `POST {serveur}/v1/chat/completions`, image en `data:image/jpeg;base64,…` dans un bloc `image_url`.
- La consigne demande 3 à 5 phrases (sujet, personnes, lieu, moment, ambiance) puis une ligne de mots-clés, sans rien inventer. Elle est écrite en français pour le français, et en anglais avec la langue cible pour les autres langues.
- Ports par défaut : Ollama `11434`, LM Studio `1234`. Pour un serveur sur un autre ordinateur, il doit écouter sur le réseau (pour Ollama : `OLLAMA_HOST=0.0.0.0`).

**Préparation de l'image (à faire) :** les modèles acceptent JPEG et PNG. Pour les RAW, on extraira d'abord l'aperçu JPEG intégré au fichier, et pour les HEIC on passera par une bibliothèque de conversion (Magick.NET ou équivalent). Les images seront réduites à environ 1 500 pixels de côté pour accélérer l'analyse. Aujourd'hui, seuls JPEG, PNG et WebP sont envoyés : les autres formats reçoivent leurs métadonnées mais pas de description.

## 6. Lightroom Classic

Requête utilisée (lecture seule) :

```sql
SELECT f.id_local, r.absolutePath, fo.pathFromRoot, f.idx_filename
FROM AgLibraryFile f
JOIN AgLibraryFolder fo ON fo.id_local = f.folder
JOIN AgLibraryRootFolder r ON r.id_local = fo.rootFolder
```

Chemin complet = `absolutePath` + `pathFromRoot` + `idx_filename`.

- Lightroom ouvert verrouille le catalogue : en cas d'erreur `SQLITE_BUSY`, le logiciel copie le `.lrcat` (et son `-wal`) dans un dossier temporaire et lit la copie.
- Tous les catalogues sont chargés dans un index en mémoire (chemin normalisé ➜ références), ce qui permet une recherche instantanée pour chaque photo.
- Normalisation : `/` partout, minuscules, accents en forme Unicode composée (macOS stocke parfois les noms en forme décomposée), puis correspondances de préfixes définies par l'utilisateur.
- Les copies virtuelles Lightroom pointent vers le même fichier : elles donnent une seule référence par fichier.

## 7. Tests et intégration continue

- `dotnet test` lance les tests du noyau : scan, base de données et recherche, lecture d'un mini-catalogue Lightroom, normalisation des chemins Mac/Windows, format des requêtes Ollama et OpenAI (serveur simulé), pipeline complet.
- GitHub Actions compile et teste sur **macOS (Apple Silicon)** et **Windows** à chaque push.

## 8. Prochaines étapes

1. Conversion RAW/HEIC et réduction des images.
2. Écran de réglages persistant (fichier JSON dans le dossier de l'application), test de connexion au serveur IA et liste des modèles disponibles.
3. Files parallèles (Channels) et nombre d'appels IA simultanés réglable.
4. Fiche détaillée d'une photo : vignette, métadonnées, catalogues Lightroom.
5. Filtres de recherche (date, appareil, lieu, catalogue).
6. Paquets d'installation : `.app` signée et notarisée pour macOS, installeur Windows.
