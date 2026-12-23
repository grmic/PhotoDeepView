# Getting started

*For starting with PhotoDeepView without being a computer specialist. The first time, most of the time goes into downloading the AI models. Version française : [Mise en route](../mise-en-route.md).*

PhotoDeepView organises your photos in a database where you can find them by typing what you are looking for ("a red-haired woman seen from behind"). To understand what is in the pictures, it relies on an **artificial intelligence (AI) that runs on your computer**: your photos never go to the Internet.

There are two paths:

- **The simplest: the built-in model.** Only one program to install, PhotoDeepView. It downloads the AI model when you ask and runs it itself. Follow sections 1, 2, 2a and 5.
- **With LM Studio**, a free program that runs AI models. PhotoDeepView sends it the photos and LM Studio answers. Follow sections 1 to 5, without 2a.

In both cases there are **two AI models**:

- a **vision model**, which looks at each photo and describes it in a few sentences (**Qwen3-VL**, 1.6 to 6 GB depending on the version);
- an **embedding model**, which lets you search in your own words (**bge-m3**, 0.6 to 1 GB).

## 1. What you need (prerequisites)

| | Mac | Windows PC |
|---|---|---|
| **Computer** | Mac with Apple silicon (M1, M2, M3, M4 or M5). Intel Macs are not supported. | 64-bit PC (recent Intel or AMD processor) |
| **System** | macOS 14 (Sonoma) or later | Windows 11 (64-bit Windows 10 also works) |
| **Memory (RAM)** | 16 GB recommended. With 8 GB, use a smaller vision model (see below). | 16 GB recommended |
| **Graphics card** | nothing more: the Apple chip is enough | a graphics card with at least 6 GB of memory (preferably NVIDIA) makes the AI much faster. Without one it works, but slowly. |
| **Free disk space** | 15 GB with LM Studio (AI models, database and thumbnails). The built-in model needs 1.6 to 5.8 GB, plus 0.6 GB for search. | same |
| **Internet** | only for the downloads on this page | same |

**How do I know what I have?**
- On a Mac: menu  › **About This Mac**. The "Chip" line must start with "Apple M". The macOS version and the memory are shown next to it.
- On Windows: **Settings › System › About**. "System type" must say "64-bit". The memory is the "Installed RAM" line.

**How long will it take to describe my photos?** With LM Studio, on an M1 to M5 Mac or a PC with a good graphics card, count **5 to 20 seconds per photo**. 1,000 photos therefore take a few hours: start the indexing in the evening and leave the computer on. You can use PhotoDeepView in the meantime. With the built-in model, the **Test** button of the models window gives the time on your computer.

## 2. Install PhotoDeepView

1. Open the releases page: **[github.com/grmic/PhotoDeepView/releases](https://github.com/grmic/PhotoDeepView/releases)**.
2. In the most recent release, under **Assets**, download:
   - on **Windows**: the file `PhotoDeepView-…-Windows-x64.exe`;
   - on **Mac**: the file `PhotoDeepView-…-macOS-AppleSilicon.zip`.

### On Windows (allowing the program at first start)

1. Put the `.exe` file wherever you like, for example in **Documents**. There is nothing to install: it is the complete program.
2. Double-click it. The first time, Windows shows "**Windows protected your PC**": PhotoDeepView is not signed with a paid certificate yet. Click **More info**, then **Run anyway**.
   - If the **Run anyway** button does not appear: right-click the file › **Properties**, tick **Unblock** at the bottom of the General tab, then **OK**, and start it again.
3. The first start takes about ten seconds while the program prepares itself. Later starts are faster.

### On Mac (allowing the app at first start)

PhotoDeepView only runs on Macs with **Apple silicon** (M1 to M5), with macOS 14 Sonoma or later. It does not open on an Intel Mac.

1. Double-click the `.zip` file: it gives **PhotoDeepView**. Drag it into the **Applications** folder.
2. Double-click PhotoDeepView. The first time, macOS refuses to open it, because the app does not come from the App Store and is not yet notarised by Apple. Click **Done** (or **OK**).
3. Open **System Settings › Privacy & Security**. At the bottom, a message mentions PhotoDeepView: click **Open Anyway**, then confirm with your password.
4. From then on, PhotoDeepView opens normally.

Since macOS 15 Sequoia, right-click › **Open** is no longer enough: you have to go through **System Settings › Privacy & Security**, as in step 3. The **Open Anyway** button only stays there for about an hour after the attempt to open the app: if you do not see it, repeat step 2.

**As a fallback**, if the button still does not appear: open the **Terminal** app (in Applications › Utilities), paste the following line, then press Return. It removes the "downloaded from the Internet" mark from PhotoDeepView only:

```bash
xattr -dr com.apple.quarantine /Applications/PhotoDeepView.app
```

PhotoDeepView appears in French if your computer is in French, otherwise in English. You can change the language in **Settings › Interface**.

## 2a. The simplest: the built-in model

1. At first start, the **Built-in AI models** window opens by itself. Otherwise, choose **File › Built-in AI models…**.
2. The window examines your computer and says which model is advised. On that model, click **Download and use**. Nothing is downloaded without this click.
3. To search in your own words, do the same with **bge-m3**.
4. Wait for the download to finish. You can close the window, but leave PhotoDeepView open. An interrupted download resumes where it stopped.
5. Click **Test** to see the time needed per photo, then go to [section 5](#5-first-use).

![Built-in AI models](../images/en/modeles-integres.png)

Without a fast graphics card, the built-in model is very slow (more than a minute per photo on a test machine): keep it for a small library. More details in the [user guide](user-guide.md#1a-built-in-ai-models).

## 3. Install LM Studio and the AI models

*Sections 3 and 4 are only for the LM Studio path.*

1. Download **LM Studio** from **[lmstudio.ai](https://lmstudio.ai)** (download button for Mac or Windows) and install it like any other program. It is free.
2. Open LM Studio. If it offers to download a first model or to show a tour, you can skip it.
3. **The vision model.** Click the search icon (magnifying glass, "Discover") on the left. Type `qwen3-vl-8b` and choose **Qwen3-VL 8B** (author `qwen`). Click **Download**.
   - On a Mac, LM Studio often offers an **MLX** version: it is faster on Apple silicon, take it.
   - With only 8 GB of memory, take **Qwen3-VL 4B** instead.
4. **The embedding model.** Still in the search, type `bge-m3`. Choose a **GGUF** version (for example `text-embedding-bge-m3` or `bge-m3-GGUF`) and click **Download**. Careful: the MLX version of bge-m3 does not work for search.
5. **Start the server.** Click the **Developer** tab (`>_` icon, on the left). At the top, turn on the **Status: Running** switch (or "Start Server"). LM Studio shows an address like `http://localhost:1234`: this is the one PhotoDeepView will use.
6. Load the vision model: **Select a model to load** button at the top, then **Qwen3-VL 8B**. The embedding model does not need to be loaded by hand: PhotoDeepView asks LM Studio to load it when needed.

**Remember:** if you chose LM Studio, it must be open, with its server started, whenever you want PhotoDeepView to describe photos or to search in your own words. Everything else (browsing, records, duplicates, faces, export) works without it. The built-in model does not have this constraint.

*Prefer Ollama? That works too: see [Installing PhotoDeepView](installation.md#ollama).*

## 4. Connect PhotoDeepView to LM Studio

In PhotoDeepView, open **File › Settings…** (on a Mac: **PhotoDeepView › Settings…** menu, or Cmd + comma).

**"AI model" tab**
1. **Server type**: choose **OpenAiCompatible** (that is LM Studio's type).
2. **Server address**: `http://localhost:1234`.
3. Click **Refresh list**, then choose **qwen/qwen3-vl-8b** under **Model**.
4. Click **Test connection**: the message must start with "Connected".
5. **Description language**: the language the AI will write in (English by default if your computer is in English).

**"Search" tab**
1. Leave **Use the same server as the AI model** ticked.
2. Choose the **bge-m3** model in the list.
3. Click **Test**: the message must say that the model works.

Click **Save**.

![Settings](../images/en/parametres.png)

## 5. First use

1. In the main window, click **Add a folder…** and choose a photo folder. For a first try, take a small folder (about a hundred photos).
2. Check that **Describe with AI** is ticked, then click **Start indexing**.
3. A blue banner shows the progress. Photos appear in the list as they are processed, with their description. You can **Pause** or **Stop** at any time: nothing is lost, and a new indexing resumes where you left off.
4. **Search.** Check that the **Natural language** switch next to the search field is on (it is by default), then type a sentence, for example "sunset over the sea" or "black and white portrait". The closest matches come first.
5. **The record.** Click a photo to see its description, its shooting information and the Lightroom catalogs that contain it. You can correct the description: your corrections are never overwritten.
6. **In large.** Double-click a photo to show it full screen; the arrow keys move from one photo to the next and **Space** starts the slideshow. **Esc** closes the viewer.
6. **The chat.** **Chat** tab: ask a question about the selected photo ("Give me a poetic title"). If you like the answer, save it in the record.
7. **Right-click a photo**: **Show in folder**, **Open file**, **AI analysis**, export, and so on.

To go further (collections, duplicates, people, export, Lightroom), read the **[user guide](user-guide.md)**.

## 6. Good to know

- **Your photos are never modified, moved or deleted.** PhotoDeepView reads them and writes only to its own database. Your Lightroom catalogs are never modified either.
- **Your photos do not go to the Internet.** The AI runs on your computer, with the built-in model or LM Studio (or on another computer on your network if you chose so). PhotoDeepView connects to the Internet only when you ask, for example to download a model.
- **Backups.** The database is in the data folder (Mac: `~/Library/Application Support/PhotoDeepView/`; Windows: `%LOCALAPPDATA%\PhotoDeepView\`). Include it in your backups.
- **Updating.** Download the new version from the same page and replace the old one. Your database and settings are kept.

## 7. If something does not work

| Problem | Solution |
|---|---|
| "Connection failed" in the settings | Is LM Studio open, with the server started (Developer tab)? Is the address exactly `http://localhost:1234`? |
| The model list is empty | Download the vision model in LM Studio, then click **Refresh list**. |
| "Not enough free memory" message (built-in model) | Close other programs, or choose a lighter model. |
| Descriptions are very slow | Close other demanding programs. On a PC without a graphics card, try a smaller model (Qwen3-VL 4B). |
| "Natural-language search unavailable" | In **Settings › Search**, choose the GGUF version of bge-m3 and click **Test**: the message explains what is missing. |
| The Mac refuses to open PhotoDeepView | See step 3 of "On Mac" above (**Open Anyway**). |
| Windows blocks the file | **More info**, then **Run anyway**. |

More answers in the **[FAQ](faq.md)**.

---

PhotoDeepView is free software ([MIT licence](../../LICENSE), except the icon: photo © Micg, all rights reserved), provided "as is", without any warranty: you use it at your own risk. If you like it, you can [support my work](support.md).
