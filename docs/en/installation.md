# Installing PhotoDeepView

*Version 2.13.0. Version française : [Installer PhotoDeepView](../installation.md).*

PhotoDeepView runs on **macOS 14 Sonoma or later** (Apple silicon Mac, M1 to M5) and on **Windows 10 or 11** (64-bit).

**The easiest way: the ready-to-use version.** Download the `.exe` file (Windows) or `.zip` file (Mac) from the [Releases](https://github.com/grmic/PhotoDeepView/releases) page and follow [Getting started](getting-started.md), written for non-technical users. Nothing else to install: the built-in AI model is enough (LM Studio and Ollama remain possible).

This page describes the other way: installing PhotoDeepView **from its source code**, with the .NET SDK and Git. It takes about ten minutes the first time and lets you follow the very latest changes.

Descriptions and natural-language search also need AI models: the built-in model, or a server on the same computer or on another computer on the local network. See section 3.

## 1. macOS

1. **Install the .NET 10 SDK.** Download the "macOS Arm64" installer from [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0) and run it.
2. **Install Git**, if it is not already there: open Terminal and type `git --version`. macOS then offers to install the developer tools. Accept.
3. **Get PhotoDeepView.** In Terminal:

   ```bash
   cd ~/Documents
   git clone https://github.com/grmic/PhotoDeepView.git
   cd PhotoDeepView
   ```

4. **Start the application**:

   ```bash
   dotnet run --project src/PhotoDeepView.App
   ```

   The first start downloads the required libraries (about 300 MB), then compiles the application. Allow one to three minutes. Later starts take a few seconds.

**Application data**: `~/Library/Application Support/PhotoDeepView/`. This folder holds the default database, the settings, the thumbnails and the error log.

## 2. Windows

1. **Install the .NET 10 SDK and Git.** The simplest way is to open **Terminal** (or PowerShell) and type:

   ```powershell
   winget install Microsoft.DotNet.SDK.10
   winget install Git.Git
   ```

   Close and reopen Terminal so that it finds the new commands.
2. **Get PhotoDeepView**:

   ```powershell
   cd $HOME\Documents
   git clone https://github.com/grmic/PhotoDeepView.git
   cd PhotoDeepView
   ```

3. **Start the application**:

   ```powershell
   dotnet run --project src/PhotoDeepView.App
   ```

**Application data**: `%LOCALAPPDATA%\PhotoDeepView\` (for example `C:\Users\you\AppData\Local\PhotoDeepView\`).

## 3. The AI models

PhotoDeepView uses two models:

- a **vision model**, which describes photos, answers in the chat and analyses content;
- an **embedding model**, used for natural-language search.

You can choose the built-in model, LM Studio or Ollama.

### The built-in model (the simplest)

Nothing to install. In PhotoDeepView, open **File › Built-in AI models…** and download the advised model, then bge-m3 for search. See the [user guide](user-guide.md#1a-built-in-ai-models). Without a fast graphics card it is very slow: keep it for a small library.

### LM Studio (recommended on Mac)

1. Install [LM Studio](https://lmstudio.ai), version 0.4 or later.
2. Download a vision model, for example **Qwen3-VL 8B** (`qwen/qwen3-vl-8b`). On an Apple silicon Mac, the 4-bit MLX version is fast.
3. Download the embedding model **bge-m3** in its **GGUF** version. The MLX version of bge-m3 does not work as an embedding model in LM Studio.
4. **Developer** tab: start the server. It listens on port **1234**. To use it from another computer, turn on "Serve on Local Network".

PhotoDeepView itself asks LM Studio to load the embedding model if it is not loaded.

### Ollama

1. Install [Ollama](https://ollama.com).
2. In a terminal:

   ```bash
   ollama pull qwen2.5vl:7b
   ollama pull bge-m3
   ```

Ollama listens on port **11434**.

### Setting up PhotoDeepView

Open **File › Settings…** (Cmd/Ctrl + ,):

- **AI model**: choose the server type (Ollama, or "OpenAI-compatible" for LM Studio), the address (`http://localhost:1234`, or `http://192.168.1.20:1234` for another computer), then the model. **Test connection** checks the connection and lists the available models. You can add other servers on the network to go faster (user guide, section 10).
- **Description language**: English or French. By default, the language of the interface.
- **Search**: choose the embedding model (bge-m3) and click **Test**.

Without an AI model, PhotoDeepView still works: untick "Describe with AI". Metadata, thumbnails, duplicates, faces and the Lightroom link are all computed without an AI model.

## 4. First steps

1. **Add a folder…**: choose one or more photo folders.
2. **Start indexing**: photos appear as they go. You can search and look at records meanwhile.
3. Follow the [user guide](user-guide.md) for search, collections, duplicates, people and export.

## 5. Updating

With the ready-to-use version: **Help › Check for updates…** tells you whether a new version exists and opens its page; download it and replace the old application. From the source code:

Quit PhotoDeepView, then, in the `PhotoDeepView` folder:

```bash
git pull --ff-only
dotnet run --project src/PhotoDeepView.App
```

When a new version changes the database structure, PhotoDeepView first makes a backup copy next to it (`database-name.db.vN.bak`, where N is the old version). Your settings and thumbnails are kept.

## 6. Building a standalone application

The ready-to-use versions on the [Releases](https://github.com/grmic/PhotoDeepView/releases) page are built automatically by GitHub for each new version (file `.github/workflows/release.yml`): a single `PhotoDeepView.exe` file for Windows and a `PhotoDeepView.app` application for Mac. The built-in model engine (LLamaSharp and llama.cpp) is shipped with the application. Before publication, each one runs a self-test that checks the image libraries, the SQLite database, PDF creation and the face models.

To build a standalone version yourself:

```bash
# Apple silicon Mac
dotnet publish src/PhotoDeepView.App -c Release -r osx-arm64 --self-contained -o publish/mac
# 64-bit Windows, as a single .exe file
dotnet publish src/PhotoDeepView.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:IncludeAllContentForSelfExtract=true -o publish/windows
```

Then start `publish/mac/PhotoDeepView` (Mac) or `publish\windows\PhotoDeepView.exe` (Windows). The self-test runs with `PhotoDeepView --self-test`.

These versions are not signed with a paid certificate: at first start, macOS and Windows (SmartScreen) show a warning. [Getting started](getting-started.md#on-mac-allowing-the-app-at-first-start) explains how to accept it (Mac and [Windows](getting-started.md#on-windows-allowing-the-program-at-first-start)).

## 7. Uninstalling

1. Delete the application (`PhotoDeepView.app` or `PhotoDeepView.exe`), or the `PhotoDeepView` folder fetched with Git (and the `publish` folder, if it exists).
2. If you do not keep your databases, also delete the data folder (sections 1 and 2), and the databases created elsewhere with **File › New database…**.

Your photos and your Lightroom catalogs are never touched by PhotoDeepView, neither when installing nor when uninstalling.

## 8. For the curious: connections

At run time, PhotoDeepView only talks to the AI servers you entered and the websites you index. Other connections happen only when you ask: **Help › Check for updates…** (one read of the public list of versions on GitHub) and downloading a built-in model from Hugging Face. No information about you or your photos is sent. Faces are analysed on your computer, and the telemetry of ONNX Runtime (the engine of the face models) is turned off at start-up. Only compiling (`dotnet run`, `dotnet build`) may send anonymous statistics, those of the .NET tool and of Avalonia. To turn them off, add these two lines to your profile (`~/.zshrc` on Mac) or set them in the Windows environment variables:

```bash
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export AVALONIA_TELEMETRY_OPTOUT=1
```

---

PhotoDeepView is free software under the [MIT licence](../../LICENSE), provided "as is", without any warranty. To support my work: [free contribution](support.md).
