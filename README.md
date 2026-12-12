# PhotoDeepView

Référencement de photothèques personnelles avec un modèle d'IA vision hors ligne.

PhotoDeepView parcourt un dossier de photos, extrait toutes les métadonnées (EXIF, IPTC, XMP, GPS), fait décrire chaque image par un modèle vision local ou du réseau (Ollama, LM Studio ou toute API compatible OpenAI), retrouve les catalogues Lightroom Classic qui la référencent, et range tout dans une base SQLite où l'on peut chercher en texte libre.

Application de bureau pour **macOS** et **Windows**, en C# / .NET 10 et Avalonia UI.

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

## État

Squelette fonctionnel : scan, métadonnées, description IA (JPEG, PNG, WebP), lien Lightroom, base SQLite et recherche. La conversion RAW/HEIC et l'écran de réglages sont les prochaines étapes (voir l'architecture, section 8).
