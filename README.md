# PhotoDeepView

Référencement de photothèques personnelles avec un modèle d'IA vision hors ligne.

PhotoDeepView parcourt un dossier de photos, extrait toutes les métadonnées (EXIF, IPTC, XMP, GPS), fait décrire chaque image par un modèle vision local ou du réseau (Ollama, LM Studio ou toute API compatible OpenAI), retrouve les catalogues Lightroom Classic qui la référencent, et range tout dans une base SQLite où l'on peut chercher en texte libre. Une fenêtre de chat permet de poser au modèle d'autres questions sur une photo (critique artistique, légende…) et d'enregistrer les réponses validées.

Application de bureau pour **macOS** et **Windows**, en C# / .NET 10 et Avalonia UI.

- **[Guide utilisateur](docs/guide-utilisateur.md)** : comment se servir du logiciel, avec captures d'écran
- [Cahier des charges](docs/cahier-des-charges.md)
- [Architecture](docs/architecture.md)

## Prérequis

- [SDK .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0)
- Un serveur de modèle vision, par exemple :
  - Ollama : `ollama pull qwen2.5vl:7b` (port 11434)
  - LM Studio : charger un modèle vision et démarrer le serveur local (port 1234)

## Compiler, tester, lancer

```bash
dotnet build
dotnet test
dotnet run --project src/PhotoDeepView.App
```

Le dossier `bin` ne contient que les bibliothèques natives de la machine qui compile (environ 200 Mo). Pour préparer une version pour une autre plateforme : `dotnet publish src/PhotoDeepView.App -r osx-arm64` (ou `win-x64`).

**Aucune connexion sortante.** À l'exécution, PhotoDeepView ne parle qu'à vos serveurs d'IA (Ollama, LM Studio) ; les visages sont traités sur place, les modèles sont livrés avec l'application et la télémétrie d'ONNX Runtime est coupée. La télémétrie des tests (Microsoft.Testing.Platform) est désactivée dans le projet de tests. Deux outils de compilation envoient encore des statistiques anonymes au moment du `dotnet build` ; pour les couper, définissez avant de compiler :

```bash
export DOTNET_CLI_TELEMETRY_OPTOUT=1   # outil dotnet
export AVALONIA_TELEMETRY_OPTOUT=1     # Avalonia (autorisé sans licence payante)
```

## État

Première version fonctionnelle : scan, métadonnées, conversion RAW/HEIC, description IA, lien Lightroom, base SQLite et recherche, fiche modifiable, détection couleur / noir et blanc, vignettes, menu Paramètres, création et ouverture de bases, chat avec le modèle (réponses enregistrées après validation), pause et arrêt de l'indexation, suppression et exclusions, correspondance Lightroom par nom de fichier, tri et filtre des métadonnées, recherche en langage naturel (embeddings locaux, bge-m3). Prochaines étapes : voir l'architecture, section 11.
