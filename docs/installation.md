# Installer PhotoDeepView

*Version 2.12.0. English version: [Installing PhotoDeepView](en/installation.md).*

PhotoDeepView fonctionne sur **macOS 14 Sonoma ou plus récent** (Mac à puce Apple, M1 à M5) et sur **Windows 10 ou 11** (64 bits).

**Le plus simple : la version prête à l'emploi.** Téléchargez le fichier `.exe` (Windows) ou `.zip` (Mac) sur la page [Releases](https://github.com/grmic/PhotoDeepView/releases) et suivez le guide [Mise en route](mise-en-route.md), écrit pour les non-informaticiens. Rien d'autre à installer : le modèle d'IA intégré suffit (LM Studio et Ollama restent possibles).

Cette page décrit l'autre façon : installer PhotoDeepView **depuis son code source**, avec le SDK .NET et Git. Cela prend une dizaine de minutes la première fois et permet de suivre les toutes dernières modifications.

Les descriptions et la recherche en langage naturel demandent aussi des modèles d'IA : le modèle intégré, ou un serveur sur le même ordinateur ou sur un autre ordinateur du réseau local. Voir la section 3.

## 1. macOS

1. **Installer le SDK .NET 10.** Téléchargez l'installateur « macOS Arm64 » sur [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0) et lancez-le.
2. **Installer Git**, s'il n'est pas déjà là : ouvrez le Terminal et tapez `git --version`. macOS propose alors d'installer les outils de développement. Acceptez.
3. **Récupérer PhotoDeepView.** Dans le Terminal :

   ```bash
   cd ~/Documents
   git clone https://github.com/grmic/PhotoDeepView.git
   cd PhotoDeepView
   ```

4. **Lancer l'application** :

   ```bash
   dotnet run --project src/PhotoDeepView.App
   ```

   Le premier lancement télécharge les bibliothèques nécessaires (environ 300 Mo), puis compile l'application. Comptez une à trois minutes. Les lancements suivants prennent quelques secondes.

**Données de l'application** : `~/Library/Application Support/PhotoDeepView/`. Ce dossier contient la base par défaut, les réglages, les vignettes et le journal d'erreurs.

## 2. Windows

1. **Installer le SDK .NET 10 et Git.** Le plus simple est d'ouvrir **Terminal** (ou PowerShell) et de taper :

   ```powershell
   winget install Microsoft.DotNet.SDK.10
   winget install Git.Git
   ```

   Fermez puis rouvrez le Terminal pour qu'il trouve les nouvelles commandes.
2. **Récupérer PhotoDeepView** :

   ```powershell
   cd $HOME\Documents
   git clone https://github.com/grmic/PhotoDeepView.git
   cd PhotoDeepView
   ```

3. **Lancer l'application** :

   ```powershell
   dotnet run --project src/PhotoDeepView.App
   ```

**Données de l'application** : `%LOCALAPPDATA%\PhotoDeepView\` (par exemple `C:\Users\vous\AppData\Local\PhotoDeepView\`).

## 3. Les modèles d'IA

PhotoDeepView utilise deux modèles :

- un **modèle vision**, qui décrit les photos, répond dans le chat et analyse le contenu ;
- un **modèle d'embeddings**, qui sert à la recherche en langage naturel.

Vous avez le choix entre le modèle intégré, LM Studio et Ollama.

### Le modèle intégré (le plus simple)

Rien à installer. Dans PhotoDeepView, ouvrez **Fichier › Modèles d'IA intégrés…** et téléchargez le modèle conseillé, puis bge-m3 pour la recherche. Voir le [guide](guide-utilisateur.md#1-bis-les-modèles-dia-intégrés). Sans carte graphique rapide, il est très lent : réservez-le à une petite photothèque.

### LM Studio (conseillé sur Mac)

1. Installez [LM Studio](https://lmstudio.ai), version 0.4 ou plus récente.
2. Téléchargez un modèle vision, par exemple **Qwen3-VL 8B** (`qwen/qwen3-vl-8b`). Sur un Mac à puce Apple, la version MLX 4 bits est rapide.
3. Téléchargez le modèle d'embeddings **bge-m3** en version **GGUF**. La version MLX de bge-m3 ne fonctionne pas comme modèle d'embeddings dans LM Studio.
4. Onglet **Developer** : démarrez le serveur. Il écoute sur le port **1234**. Pour un usage depuis un autre ordinateur, activez « Serve on Local Network ».

PhotoDeepView demande lui-même à LM Studio de charger le modèle d'embeddings s'il n'est pas chargé.

### Ollama

1. Installez [Ollama](https://ollama.com).
2. Dans un terminal :

   ```bash
   ollama pull qwen2.5vl:7b
   ollama pull bge-m3
   ```

Ollama écoute sur le port **11434**.

### Régler PhotoDeepView

Ouvrez **Fichier › Paramètres…** (Cmd/Ctrl + ,) :

- **Modèle d'IA** : choisissez le fournisseur (Ollama ou « compatible OpenAI » pour LM Studio), l'adresse (`http://localhost:1234`, ou `http://192.168.1.20:1234` pour un autre ordinateur), puis le modèle. **Tester** vérifie la connexion et liste les modèles disponibles. Vous pouvez ajouter d'autres serveurs du réseau pour aller plus vite (guide, section 10).
- **Recherche** : choisissez le modèle d'embeddings (bge-m3) et cliquez sur **Tester**.

Sans modèle d'IA, PhotoDeepView fonctionne quand même : décochez « Décrire avec l'IA ». Les métadonnées, les vignettes, les doublons, les visages et le lien avec Lightroom sont tous calculés sans modèle d'IA.

## 4. Premiers pas

1. **Ajouter un dossier…** : choisissez un ou plusieurs dossiers de photos.
2. **Lancer l'indexation** : les photos apparaissent au fur et à mesure. Vous pouvez chercher et consulter les fiches pendant ce temps.
3. Suivez le [guide utilisateur](guide-utilisateur.md) pour la recherche, les collections, les doublons, les personnes et l'export.

## 5. Mettre à jour

Avec la version prête à l'emploi : **Aide › Rechercher une mise à jour…** indique s'il existe une nouvelle version et ouvre sa page ; téléchargez-la et remplacez l'ancienne application. Depuis le code source :

Quittez PhotoDeepView, puis, dans le dossier `PhotoDeepView` :

```bash
git pull --ff-only
dotnet run --project src/PhotoDeepView.App
```

Quand une nouvelle version fait évoluer la base, PhotoDeepView en fait d'abord une copie de sécurité à côté d'elle (`nom-de-la-base.db.vN.bak`, où N est l'ancienne version). Vos réglages et vos vignettes sont gardés.

## 6. Préparer une application autonome

Les versions prêtes à l'emploi de la page [Releases](https://github.com/grmic/PhotoDeepView/releases) sont fabriquées automatiquement par GitHub à chaque nouvelle version (fichier `.github/workflows/release.yml`) : un seul fichier `PhotoDeepView.exe` pour Windows et une application `PhotoDeepView.app` pour Mac. Le moteur du modèle intégré (LLamaSharp et llama.cpp) est livré avec l'application. Avant publication, chacune lance un auto-test qui vérifie les bibliothèques d'images, la base SQLite, la création de PDF et les modèles de visages.

Pour fabriquer vous-même une version autonome :

```bash
# Mac à puce Apple
dotnet publish src/PhotoDeepView.App -c Release -r osx-arm64 --self-contained -o publication/mac
# Windows 64 bits, en un seul fichier .exe
dotnet publish src/PhotoDeepView.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:IncludeAllContentForSelfExtract=true -o publication/windows
```

Lancez ensuite `publication/mac/PhotoDeepView` (Mac) ou `publication\windows\PhotoDeepView.exe` (Windows). L'auto-test se lance avec `PhotoDeepView --self-test`.

Ces versions ne sont pas signées par un certificat payant : au premier lancement, macOS et Windows (SmartScreen) affichent un avertissement. La [Mise en route](mise-en-route.md#sur-mac-autoriser-lapplication-au-premier-lancement) explique comment l'accepter (Mac et [Windows](mise-en-route.md#sur-windows-autoriser-le-logiciel-au-premier-lancement)).

## 7. Désinstaller

1. Supprimez l'application (`PhotoDeepView.app` ou `PhotoDeepView.exe`), ou le dossier `PhotoDeepView` récupéré avec Git (et le dossier `publication`, s'il existe).
2. Si vous ne gardez pas vos bases, supprimez aussi le dossier des données (sections 1 et 2), ainsi que les bases créées ailleurs avec **Fichier › Nouvelle base…**.

Vos photos et vos catalogues Lightroom ne sont jamais touchés par PhotoDeepView, ni à l'installation ni à la désinstallation.

## 8. Pour les curieux : les connexions

À l'exécution, PhotoDeepView ne parle qu'aux serveurs d'IA que vous avez indiqués et aux sites web que vous indexez. Les autres connexions n'ont lieu que si vous les demandez : **Aide › Rechercher une mise à jour…** (lecture de la liste publique des versions sur GitHub) et le téléchargement d'un modèle intégré depuis Hugging Face. Aucune information sur vous ni sur vos photos n'est envoyée. Les visages sont analysés sur votre ordinateur, et la télémétrie d'ONNX Runtime (le moteur des modèles de visages) est coupée dès le lancement. Seule la compilation (`dotnet run`, `dotnet build`) peut envoyer des statistiques anonymes, celles de l'outil .NET et d'Avalonia. Pour les couper, ajoutez ces deux lignes à votre profil (`~/.zshrc` sur Mac) ou définissez-les dans les variables d'environnement de Windows :

```bash
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export AVALONIA_TELEMETRY_OPTOUT=1
```

---

PhotoDeepView est un logiciel libre sous [licence MIT](../LICENSE.fr.md), fourni « en l'état », sans aucune garantie. Pour soutenir mon travail : [contribution libre](soutenir.md).
