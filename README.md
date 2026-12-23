# PhotoDeepView

<img src="src/PhotoDeepView.App/Assets/app-icon.png" width="96" alt="Icône de PhotoDeepView : papillon blanc sur des fougères">

Référencement de photothèques personnelles avec un modèle d'IA vision hors ligne. *English below.*

PhotoDeepView parcourt un dossier de photos, extrait toutes les métadonnées (EXIF, IPTC, XMP, GPS), fait décrire chaque image par un modèle vision intégré, local ou du réseau (Ollama, LM Studio ou toute API compatible OpenAI), retrouve les catalogues Lightroom Classic qui la référencent, et range tout dans une base SQLite où l'on peut chercher en texte libre. Une fenêtre de chat permet de poser au modèle d'autres questions sur une photo (critique artistique, légende…) et d'enregistrer les réponses validées.

Application de bureau pour **macOS** (puce Apple, macOS 14 ou plus récent) et **Windows 10/11**, en français ou en anglais, en C# / .NET 10 et Avalonia UI.

## Télécharger

**[Version prête à l'emploi (Releases)](https://github.com/grmic/PhotoDeepView/releases)** : un fichier `.exe` pour Windows, une application `.app` (dans un `.zip`) pour Mac. Rien d'autre à installer : PhotoDeepView peut faire tourner lui-même un modèle d'IA (LM Studio ou Ollama restent possibles).

## Documentation

- **[Mise en route](docs/mise-en-route.md)** : pas à pas pour les non-informaticiens (prérequis, installation, modèles d'IA intégrés ou LM Studio, premiers réglages)
- **[Guide utilisateur](docs/guide-utilisateur.md)** : comment se servir du logiciel, avec captures d'écran
- **[FAQ](docs/faq.md)** : confidentialité, modèles, recherche, doublons, sauvegardes
- [Installer depuis le code source](docs/installation.md)
- [Historique des versions](CHANGELOG.md)
- [Cahier des charges](docs/cahier-des-charges.md)
- [Documentation technique](docs/documentation-technique.md) : fonctionnement, dépendances, fichiers de configuration, modèle de données, compilation
- [Notes d'architecture](docs/architecture.md) : détails des algorithmes

## Licence et soutien

PhotoDeepView est un logiciel libre sous **[licence MIT](LICENSE)** ([traduction française indicative](LICENSE.fr.md)). Il est fourni « en l'état », sans aucune garantie : vous l'utilisez sous votre propre responsabilité, et l'auteur ne peut être tenu responsable des conséquences de son utilisation. Composants tiers : [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md).

**Exception : l'icône** est une photo de l'auteur, **© Micg, tous droits réservés** : elle n'est pas sous licence MIT ([détails](packaging/icon/LICENSE-ICON.md)).

**Soutenir mon travail.** Le logiciel est gratuit. Si vous souhaitez soutenir mon travail artistique, vous pouvez verser une contribution libre par PayPal : voir **[Soutenir mon travail](docs/soutenir.md)**.

## Pour les développeurs

Prérequis : [SDK .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0). Pour les descriptions : un modèle intégré (téléchargé depuis l'application) ou un serveur (Ollama `ollama pull qwen2.5vl:7b`, port 11434 ; ou LM Studio, port 1234).

```bash
dotnet build
dotnet test
dotnet run --project src/PhotoDeepView.App
```

Le dossier `bin` ne contient que les bibliothèques natives de la machine qui compile (environ 200 Mo). Les versions publiées sont fabriquées par `.github/workflows/release.yml` à chaque étiquette `v*` (exe Windows en un seul fichier, `.app` Mac signée ad hoc), après un auto-test (`PhotoDeepView --self-test`).

**Aucune connexion sans votre demande.** À l'exécution, PhotoDeepView ne parle qu'à vos serveurs d'IA (Ollama, LM Studio) et aux sites que vous indexez, plus GitHub si vous choisissez Aide › Rechercher une mise à jour et Hugging Face si vous téléchargez un modèle intégré ; les visages sont traités sur place, leurs modèles sont livrés avec l'application et la télémétrie d'ONNX Runtime est coupée. La télémétrie des tests (Microsoft.Testing.Platform) est désactivée dans le projet de tests. Deux outils de compilation envoient encore des statistiques anonymes au moment du `dotnet build` ; pour les couper, définissez avant de compiler :

```bash
export DOTNET_CLI_TELEMETRY_OPTOUT=1   # outil dotnet
export AVALONIA_TELEMETRY_OPTOUT=1     # Avalonia (autorisé sans licence payante)
```

Les textes de l'interface sont dans `src/PhotoDeepView.App/Resources/Strings.resx` (français) et `Strings.en.resx` (anglais) ; les messages du moteur passent par `L.T("texte français")`, traduits dans `src/PhotoDeepView.Core/Localization/English.cs`. Un test vérifie que chaque texte a sa traduction.

Les captures d'écran du guide se refont avec `dotnet run --project tools/PhotoDeepView.Screenshots` (base de démonstration, sans écran ; `PDV_LANG=en` pour les captures anglaises).

## État

Version 2.12 : modèle d'IA intégré, sans autre logiciel (LM Studio et Ollama restent possibles). 2.9 : archive à partager, anonymisée (noms, visages, GPS, numéros de série, dossiers) et chiffrée en AES-256, avec aperçus. 2.8 : comparaison des descriptions entre modèles, côte à côte, sans rien remplacer sans votre accord. 2.7 : langage de filtres (recherche précise commençant par `?`, requêtes enregistrées), table des emplacements des photos avec aperçu. 2.6 : sauvegarde du travail humain, corbeille, recherche avancée par critères techniques, priorités de l'IA. 2.0 : filtre par emplacement (dossiers, disques et sites web à afficher, enregistré avec les collections), indexation des images de votre site web (robots.txt respecté) avec leur original retrouvé dans la bibliothèque. Avant : suivi des tirages et des ventes (format, papier, édition limitée, prix, acheteur ; récapitulatif et avertissements, données gardées sur l'ordinateur), traductions des descriptions par l'IA locale (texte seul, une photo ou toute la base, corrections à la main protégées), recherche par couleur dominante (couleurs mesurées sur l'ordinateur), frise chronologique (années, mois, jours), textes de publication (légende, légende pour les réseaux, texte alternatif rédigés par l'IA locale et validés par vous), ordre d'exposition proposé par l'IA ou par transitions visuelles, mots-clés hiérarchiques (thésaurus, fusion, renommage, mots-clés de Lightroom), disques externes (photos hors ligne consultables, fichiers déplacés retrouvés et reliés), séries et projets (séances proposées sur l'ordinateur, validées par vous), sauvegarde et transfert de la base entre Mac et PC (archive, chemins adaptés), recherche par image (photos semblables par composition, lumière, couleurs ou sujet, calculées sur l'ordinateur), visionneuse plein écran et diaporama, statistiques de la base, recherche de mise à jour sur demande, interface en français et en anglais, versions prêtes à l'emploi pour Windows et Mac, indexation de plusieurs dossiers (métadonnées, RAW et HEIC, couleur ou noir et blanc), descriptions et analyse détaillée par un modèle vision local, plusieurs serveurs d'IA en parallèle, lien avec Lightroom Classic, recherche classique et en langage naturel (bilingue), collections intelligentes, surveillance des dossiers, doublons et photos semblables, personnes (visages reconnus sur l'ordinateur), export avec attributs au choix (planche-contact PDF, CSV, mini-site HTML hors ligne, copie), liste ou grille avec zoom, fiche modifiable et chat. Détails : [CHANGELOG](CHANGELOG.md).

---

## English

PhotoDeepView catalogs personal photo libraries with an offline AI vision model. It goes through your photo folders, reads all metadata (EXIF, IPTC, XMP, GPS), has each picture described by a vision model that is either built in or running on your computer or local network (LM Studio, Ollama or any OpenAI-compatible API), finds the Lightroom Classic catalogs that contain each photo, and stores everything in a database you can search in plain language. No photo is sent to the Internet, and your files are never modified.

Desktop application for **macOS** (Apple silicon, macOS 14 or later) and **Windows 10/11**, in English or French.

- **[Download the ready-to-use version (Releases)](https://github.com/grmic/PhotoDeepView/releases)**: a `.exe` for Windows, a `.app` (in a `.zip`) for Mac. Nothing else to install: PhotoDeepView can run an AI model itself (LM Studio or Ollama remain possible).
- **[Getting started](docs/en/getting-started.md)**: step by step for non-technical users (prerequisites, installation, built-in AI models or LM Studio, first settings)
- **[User guide](docs/en/user-guide.md)**, **[FAQ](docs/en/faq.md)**, [Installing from source](docs/en/installation.md), [Technical documentation](docs/en/technical-documentation.md)

**Licence.** Free software under the **[MIT licence](LICENSE)**, provided "as is", without any warranty: you use it at your own risk. Third-party components: [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md). **Exception:** the icon is a photo by the author, **© Micg, all rights reserved**, not MIT-licensed ([details](packaging/icon/LICENSE-ICON.md)).

**Support my work.** The software is free. If you would like to support my artistic work, you can make a free contribution via PayPal: see **[Support my work](docs/en/support.md)**.
