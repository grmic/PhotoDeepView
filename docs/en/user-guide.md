# PhotoDeepView user guide

*Version 2.13.0. This guide is updated with every change to the software. To get started step by step, see [Getting started](getting-started.md); to install from the source code, [Installing PhotoDeepView](installation.md); short answers are in the [FAQ](faq.md). Version française : [Guide utilisateur](../guide-utilisateur.md).*

*Screenshots marked "(French interface)" have not been redone in English yet; the buttons are in the same place.*

PhotoDeepView catalogs a personal photo library. It goes through a folder of photos, reads all their metadata, has each picture described by an AI vision model running on your computer or on your network, finds the Lightroom Classic catalogs that contain each photo, and stores everything in a database you can query in plain language.

Nothing leaves your network: no photo is sent to the Internet. PhotoDeepView connects to the Internet only when you ask: to index a website (section 2a), to download a built-in AI model (section 1a) or to check for updates (section 12). No information about you or your photos is sent.

**Your files are never modified or deleted.** PhotoDeepView reads photos and Lightroom catalogs without ever writing to them. It only writes to its own database.

**Your work is protected independently of the AI.** PhotoDeepView can rebuild its database from the originals, but never relies on the AI to keep your work: people's names, corrected descriptions, kept chat answers, series, keywords, prints and collections are backed up automatically in a separate file, and are reapplied after a full re-index (section 9, [Human work backup](#human-work-backup)).

![Main window](../images/en/fenetre-principale.png)

## Contents

1. [Before you start](#1-before-you-start)
   - [Built-in AI models](#1a-built-in-ai-models)
2. [Indexing a photo folder](#2-indexing-a-photo-folder)
   - [Quick pass, then AI](#quick-pass-then-ai)
   - [AI description priorities](#ai-description-priorities)
   - [Following the indexing](#following-the-indexing)
   - [Indexing a website](#2a-indexing-a-website)
3. [Browsing and searching](#3-browsing-and-searching)
   - [Advanced search](#advanced-search)
   - [Filter language](#filter-language)
   - [Filtering by location](#filtering-by-location)
   - [Full-screen viewer and slideshow](#3a-full-screen-viewer-and-slideshow)
   - [Searching by image](#3b-searching-by-image)
   - [Searching by colour](#3c-searching-by-colour)
   - [Timeline](#3d-timeline)
4. [A photo's record](#4-a-photos-record)
   - [AI analysis (right-click)](#ai-analysis-right-click)
   - [Compare descriptions between models](#compare-descriptions-between-models)
   - [Detailed content analysis](#4a-detailed-content-analysis)
5. [Metadata](#5-metadata)
6. [The Lightroom link](#6-the-lightroom-link)
7. [Talking to the model (Chat)](#7-talking-to-the-model-chat)
8. [Deleting photos from the index](#8-deleting-photos-from-the-index)
   - [The trash](#the-trash)
   - [Duplicates and similar photos](#8a-duplicates-and-similar-photos)
   - [People](#8b-people)
   - [Exporting](#8c-exporting)
      - [Printing](#printing)
   - [Series and projects](#8d-series-and-projects)
   - [Hierarchical keywords](#8e-hierarchical-keywords)
   - [External drives and missing files](#8f-external-drives-and-missing-files)
      - [Photo locations](#photo-locations)
   - [Publishing texts](#8g-publishing-texts)
   - [Prints and sales](#8h-prints-and-sales)
   - [Description translations](#8i-description-translations)
9. [Index databases](#9-index-databases)
   - [Backing up and transferring the database](#backing-up-and-transferring-the-database)
   - [Share an anonymized, encrypted archive](#share-an-anonymized-encrypted-archive)
   - [Human work backup](#human-work-backup)
   - [Statistics](#database-statistics)
   - [Model performance](#9a-model-performance)
10. [Settings](#10-settings)
11. [Supported formats](#11-supported-formats)
12. [Troubleshooting](#12-troubleshooting)
   - [Error log](#error-log)
   - [Checking for updates](#checking-for-updates)

## 1. Before you start

The easiest way is to follow [Getting started](getting-started.md): downloading the ready-to-use version for Windows or Mac, choosing the AI models and the first settings. Installing from the source code is described in [Installing PhotoDeepView](installation.md).

For descriptions, you need an AI vision model. There are three options:

- **The built-in model** (the simplest): PhotoDeepView runs the model itself, with no other software. See section [1a](#1a-built-in-ai-models).
- **LM Studio**: load a vision model and start the local server. It listens on port 1234.
- **Ollama**: install it, then download a vision model, for example `ollama pull qwen2.5vl:7b`. It listens on port 11434.

The server (LM Studio or Ollama) can run on another computer on the local network. Enter its address in the settings (for example `http://192.168.1.20:11434`).

PhotoDeepView also works without an AI model: untick "Describe with AI". Metadata, thumbnails, colour / black-and-white detection and the Lightroom link are then saved without a description.

## 1a. Built-in AI models

PhotoDeepView can run an AI model itself. LM Studio and Ollama are then not needed. It is your choice: LM Studio, Ollama and network servers work as before.

**Open the window.** Menu **File › Built-in AI models…**. You can also go through **Settings › AI model**: choose the **Server type** "Built into PhotoDeepView", then click **Built-in models…**. At the very first start of a new installation, the window opens once by itself. Nothing is downloaded without a click from you.

![Built-in AI models](../images/en/modeles-integres.png)

**Choose a model.** The window examines the computer (memory, graphics card) and says which model is advised. Each model has a card with its size, the memory it needs and its licence.

| Model | To download | Memory while working | Good to know |
|---|---|---|---|
| **Qwen3-VL 2B** | 1.6 GB | about 2.9 GB | the fastest. Simpler descriptions, with more errors in details: in our tests, its detailed analysis called a moth a "fly" |
| **Qwen3-VL 4B** | 3.0 GB | about 4.7 GB | a good balance |
| **Qwen3-VL 8B** | 5.8 GB | about 7.8 GB | the most accurate. Needs a recent Mac or a good graphics card |
| **bge-m3** | 0.6 GB | about 0.9 GB | for natural-language search |

The Qwen3-VL models are under the Apache 2.0 licence, bge-m3 under the MIT licence.

The advice follows these guidelines:

| Your computer | Advised model |
|---|---|
| Apple silicon Mac with 8 GB of memory | 2B |
| Apple silicon Mac with 16 GB | 4B |
| Apple silicon Mac with 24 GB or more | 8B |
| Graphics card with 4 GB of its own memory | 2B |
| Graphics card with 8 GB | 4B |
| Graphics card with 12 GB | 8B |
| No fast graphics card | 2B |

**Download.** Click **Download and use**. The files come from Hugging Face (huggingface.co). Their exact version is fixed and their integrity is checked (SHA-256) before use. Free disk space is checked.

- **Stop** interrupts the download. **Resume download** continues where it stopped.
- You can close the window: the download continues while PhotoDeepView is open.
- Models are stored in the `modeles` subfolder of the data folder. **Change folder…** lets you choose another one.

**Use.** **Use this model** selects a model that is already installed. If you opened the window from Settings, then click **Save**. Description and search are independent: description can use the built-in model while search stays on LM Studio, or the reverse. Switching descriptions to the built-in model keeps the search server. Changing the search model means all records are prepared again (section 3).

**Test.** The **Test** button of a description model describes one photo of the database, without saving anything. It shows the time taken and an estimate for 1,000 photos.

**Delete.** **Delete** asks for confirmation, then erases only the model's files.

**Speed.** The model uses the graphics chip on Apple silicon Macs (Metal) and, on Windows, a compatible graphics card (Vulkan). Otherwise the processor works alone, much more slowly. On a 4-core test machine without a graphics card, count about 1.5 minutes per photo with 2B and close to 3 minutes with 4B. So without a graphics card, keep this option for a small library. Speed on Mac and on Windows with a graphics card has not been measured yet: use **Test** to find yours.

**Memory.** The built-in model handles one request at a time. It is loaded at first use and released after 10 minutes without use. Free memory is checked before loading. If there is not enough, a message says so: close LM Studio for example, or take a lighter model. During an indexing, the task then stops and the remaining photos wait for the next one.

**If PhotoDeepView closes by itself.** The model runs inside PhotoDeepView: if the engine crashes, the program closes. At the next start, it does not reload that model on its own. Choose a lighter model, or click **Test** to try again. Indexing resumes where it stopped.

## 2. Indexing a photo folder

1. Click **Add a folder…** and choose one or more folders. You can add as many as you like, for example one folder per drive or per year. The list is remembered.
2. For each folder, leave **Include subfolders** ticked to index its subfolders too (the default), or untick it to process only that folder. The **✕** button removes a folder from the list: its photos already indexed stay in the database. A folder that cannot be found (drive unplugged) is flagged and skipped by indexing. A photo that is in two folders of the list is processed only once.
3. Tick **Describe with AI** if you want a description of each photo. The model in use is shown to the right of the buttons. Then choose the mode next to the box (**Quick pass, then AI** by default) and, if needed, the **Image sent:** size (1536 px by default). See "Quick pass, then AI" below.
4. Click **Start indexing**.

The status line shows the progress, the number of photos processed and the errors.

![Indexing paused (French interface)](../images/indexation-pause.png)

**The task banner.** During an indexing, a detailed analysis or a new description, a blue banner appears at the top of the window. It shows the task name, a progress bar, the number of photos processed out of the total and the current photo. It stays visible as long as the task runs, with its buttons:

- **Pause** suspends the work after the current photo. The banner says "paused" and the button becomes **Resume**.
- **Stop** ends the task after the current photo.

**A task only stops when you ask.** You can search, open records, edit them or use the chat while it runs: it continues.

**Automatic pause during a search or the chat.** As soon as you start a natural-language search or ask the chat a question, the running task waits after the current photo. The banner says "waiting: your search or the chat goes first". The AI model thus answers your request first, and the task resumes on its own as soon as it is done. You have nothing to do. If the model does not answer in time or the server cannot be reached, the task does not stop: the banner says so, the photo is retried after a short wait (10 seconds, then up to 2 minutes), skipped after three attempts, and the task continues with the next one.

**AI server down.** (This paragraph is about servers, not the built-in model.) If LM Studio or Ollama stops responding during indexing (application closed, computer asleep, network down), the photos are not counted as errors. PhotoDeepView checks the server at growing intervals (5 s, 10 s, 20 s, 40 s, 1 min, then every 2 min) and resumes as soon as it responds. An orange banner shows the server, the cause, the duration and the next check, for example "⚠ AI server 192.168.1.20:1234 unreachable for 3 min (Connection refused by the AI server: is LM Studio or Ollama running, with its server started?). New check in 40 s, attempt 5.", then "✓ AI server 192.168.1.20:1234: reconnected.".

- A busy server (errors 429, 500, 502, 503, 504) gets two more attempts.
- A timeout while the server is responding remains an error for that photo only (the model is too slow).
- With several servers, a working server takes over the photo of a down server once there is nothing else left to process. After the maximum wait (30 minutes by default, see section 10), the down server gives back its photo and stops.
- If all servers are down, indexing stops cleanly with a message. The remaining photos will be processed next time: just start indexing again.

**No sleep during tasks.** By default, the computer does not go to sleep during indexing and other tasks (option in **Settings › AI model**). The display may turn off. On a Mac laptop on battery, closing the lid still puts it to sleep: leave the lid open.

In both cases, everything already processed stays saved. A new indexing of the same folder resumes where you left off: unchanged photos are not processed again.

**Browsing during indexing.** Photos appear in the list as they are processed. You can open, search and edit them without waiting for the end.

**Detailed analysis during indexing (option).** If **Settings › AI model › Analyse content in detail during indexing** is ticked, the model also lists the visible elements of each photo (see section 4a). Indexing then takes about twice as long.

**Watching folders (option, off by default).** Tick **Watch these folders and index new photos automatically** under the folder list. While PhotoDeepView is open, photos added or changed in these folders are indexed on their own, about ten seconds after the copy ends (for example after emptying a memory card). The banner shows "Watching: n new or changed photo(s)". If another task is already running, the new photos wait until it is finished. A photo deleted or renamed outside the software is never removed from the database. For photos added while the software was closed, start an indexing: only new or changed photos are processed.

**Indexing again.** A photo changed on disk is processed again. The corrections you made by hand in a record are kept.

### Quick pass, then AI

Describing thousands of photos with AI takes time. The choice to the right of **Describe with AI** (visible only when the box is ticked) lets you work in two steps:

- **Quick pass, then AI** (default): all photos are first indexed without AI (metadata, fingerprint, colours, faces, Lightroom link). This takes a few minutes, even for thousands of photos. The AI then describes the photos that have no description, without redoing the work of the first pass.
- **Quick pass only (AI later)**: only the first pass is done. You start the AI when you want.
- **Single pass (photo by photo)**: each photo is fully processed, description included, before the next one. This is how it worked before.

The banner first shows "Quick pass (no AI): …", then "AI description: N photo(s)".

**Browse as soon as the quick pass ends.** Photos can immediately be searched by file name, date, camera, place, keywords and people. Natural-language search and descriptions come with the AI pass.

**Start the AI later.** The **File › Describe photos without description** menu starts the AI pass on all photos in the database that are waiting for a description. You can do it at night, for example. Photos on an unplugged drive are left for later.

**Stop and resume.** **Stop** keeps the descriptions already made. When you start again, the AI continues where it stopped.

**Several photos at a time.** The quick pass (and any indexing without AI) processes several photos at the same time, one per core used: by default half of the computer's cores. The banner shows it (" — 6 photos at a time"). Set the number in **Settings › AI model › Cores used by the quick pass**: more cores is faster, but the computer is less available for other work. AI description keeps one photo at a time per server: the model already uses the whole graphics chip.

**Priority folders.** The **↑** button at the start of each folder row moves that folder up the list. The AI describes photos in the order of the list, the first folder first. For finer priorities (a year, a rating, a catalog…), see the next section.

**Size of the image sent.** The **Image sent:** choice offers 768 px, 1024 px, 1280 px, 1536 px (default) and 2048 px. Smaller is faster, larger gives the model more detail. For example, 1024 px is noticeably faster than 1536 px. It is the same setting as in **Settings › AI model**, where you can type any value from 512 to 4096.

### AI description priorities

You can choose which photos the AI describes first: the 2026 photos, then those of a folder, then photos rated 4 stars and above, and so on. The **AI priorities…** button, to the left of **Start indexing** (or **File › AI description priorities…**), opens the priority queue.

![AI description priorities](../images/en/priorites-ia.png)

![Editing a priority criterion](../images/en/critere-priorite.png)

- **Add a criterion…** opens a form. A photo matches the criterion if it meets **all** the conditions filled in; conditions left empty are ignored. Possible conditions:
  - **shot date** ("2026", "2026-05" or "2026-05-01"), **camera**, **lens**, focal length, aperture, ISO, shutter speed, orientation, format, faces: these are the criteria of the [advanced search](#advanced-search);
  - **locations**: one or more folders; or **only photos on the external drives connected right now**, to make the most of a drive while it is there;
  - **minimum rating** (stars) and **colour label**, read from the XMP metadata written by Lightroom, Bridge or Capture One. A rating set in Lightroom is only known if Lightroom wrote it into the file or its .xmp file;
  - **Lightroom catalog**: a specific catalog, or **in any catalog** (the photos you have worked on);
  - **series**, **collection** (its classic search is run again), **people** (with faces, or with a named person), **keyword** (sub-keywords included);
  - **file types** (RAW, JPEG, HEIC, others) and **indexed within N days**;
  - a **filter query** (`person:Marie and rating>=4`, without the `?`) for everything the form does not cover: see [Filter language](#filter-language). A query saved with ★ also becomes a criterion through **Add to the AI description priorities**;
  - the **order within the criterion**: usual order, most recently taken or oldest taken first, or most recently added first.
- Criteria apply **in the order of the list**: **↑** and **↓** arrows to move them, **Edit…** (or double-click) and **Remove**. A photo counts only once, in the first criterion it matches. Under each criterion, the number of photos without description that match it.
- **Afterwards**: **Then continue normally with the other photos**, or **Then stop (the other photos wait)** (start again later or change your choice). With **continue**, the banner counts all the photos to describe and says how many go first, for example "AI description: 1528 priority photo(s), then 93508 other(s)". To describe only the photos matching the criteria, choose **Then stop**.
- **Presets**: give the queue a name and **Save as preset**; **Load** puts it back later.
- The **Apply these priorities to the AI description** box turns the queue on or off without erasing it. The button in the main window reads "AI priorities: N criterion(s)" while it is active.

The queue applies after the quick pass of an indexing and to **File › Describe photos without description**. The folders in the list break ties within a criterion and decide the order of the other photos.

**Describe first.** Right-click photos in the list, then **AI analysis › Describe photos without description first**: these photos are described right away, then the priority queue continues. **File › Describe the displayed photos first** does the same with all the results of a search. Photos that are already described are left as they are (to redo them, use [AI analysis › Description…](#ai-analysis-right-click)).

### Following the indexing

During indexing, the blue banner shows the speed next to the counter, for example "12 images/min (last 5 min) · 10 since start". Only photos described by the model count (or indexed, without AI): photos already described, simply skipped, do not count, and neither does paused time.

- **One line per AI server**: its address, its IP address in brackets, the full path of the current photo and its speed, for example "192.168.1.20:1234 (192.168.1.20)  /full/path/photo.jpg  6 images/min · 42 photo(s)". Without AI, the line reads "this computer (no AI)".
- **Errors** only appear if there are any, with their number and the last one.
- **Collapse the banner** with the **▾** button (then **▸** to open it again): it then fits on one line with the title, the counter and the speed. The **Photo folders** area collapses the same way and shows "N folder(s): names". Both choices are remembered from one session to the next.
- **Freeze view**: this box, above the list, stops the list or grid from changing during indexing. A "N new image(s): show" button adds them when you decide. Unticking the box does the same. Without freezing the view, the list follows the indexing: when more than 50 new photos arrive at once, it is rebuilt in one go, at most every 10 seconds, instead of inserting them one by one. The selected photo stays selected, and an edit in progress in its record is not lost.

## 2a. Indexing a website

PhotoDeepView can also index the images of a website, usually your own (portfolio, shop, blog). This shows you **which photos of your library are published, and where**.

1. Menu **File › Websites…**.
2. Type the site address, for example `https://www.my-site.ch`, and the maximum number of pages to read (200 by default, up to 5000).
3. Click **Index the site**. Progress is shown in the banner of the main window, with **Pause** and **Stop**.

![Websites](../images/en/sites-web.png)

**How the site is read.** PhotoDeepView reads the pages like a visitor, without running any JavaScript: it starts from the given page, reads the site's sitemap if there is one, then follows the links to other pages of the **same site**, up to the chosen number of pages. It respects the site's `robots.txt` file (forbidden pages, delay between requests) and waits at least half a second between two requests, so as not to overload the server. It identifies itself as "PhotoDeepView". The images found in the pages are kept: image tags (including the largest version offered by the site and images loaded on scroll), links to a large image, the sharing image and block background images. When the site publishes the same image in several sizes, only the largest is kept.

**The images.** Only real JPEG, PNG and WebP photos of at least 400 pixels on a side are kept: icons, logos and buttons are ignored. The format is checked from the file content, not from its name. The images are copied into a cache next to the database (folder `database-name-web`), then indexed like your photos: AI description, detailed analysis if enabled, visual fingerprint, colours, faces. The record of a web image shows its address, the page or pages where it appears and its alternative text.

**The original in your library.** After indexing, PhotoDeepView looks for the original of each image among your photos, using search by image. It compares the images themselves, never the file names: `DSF1234.RAF` is found even if the site published it as `papillon-blanc-expo.jpg`. Three cases:

- **same file**: identical content;
- **same image**: different size, compression or black and white, the most common case for a web export;
- **probable link with the original**, with a percentage: crop, edit or flipped image. The record shows "Probable link with the original: DSF1234.RAF (78 %). To check: compare the two images, then confirm or reject."

The percentage combines the image fingerprint, the comparison of colours, light and composition and, if natural-language search is configured, the subject of the image. For each web image, PhotoDeepView also keeps up to five **possible originals**: the **Possible originals (N)** button in the record shows them in the list, with their percentage.

**Check by the local AI.** If the box **Have the local AI check the probable links (compares the web image and the original side by side)** is ticked in the Websites window (ticked by default), PhotoDeepView sends your vision model the web image and the possible original side by side, and asks whether they are the same shot. If it confirms, the record shows "confirmed by the AI, confidence {n} %"; if it refuses, the suggested original is removed and the next candidate is tried (three at most). Nothing leaves your computer or your local network. Search by image needs the visual signatures of your photos: if some are missing, the Websites window says so, with a **Compute now** button.

Sites often strip the metadata of images. When the original is found, its shooting date, camera and place complete the record of the web image (empty fields only). The original's record in turn shows **Published on the web**, with the pages and an **Open** button for each address, and **Show the web images**.

In the record of a web image:

- **Show the original** displays the photo from the library;
- **Not the original** removes the suggestion; PhotoDeepView will no longer look for an original for this image;
- **Look for the original again** restarts the automatic search, then the AI check if enabled (the AI judges the similar photos again). An animated bar and a sentence under the summary show the progress, then the result: original found, confirmed by the AI, probable link with its percentage, or no similar photo. If some photos have no visual signature yet, the sentence says so;
- **Possible originals (N)** shows the similar photos, with their percentage and the AI's opinion.

![Image from a website in the list](../images/en/fiche-image-web.png)

To choose the original yourself, select the web image and its photo in the list (Cmd/Ctrl + click), then right-click › **Link the web image to its original**.

**The Websites window** lists the indexed sites, with their number of images, pages read and the date of the last update. For each site:

- **Update** reads the site again. Images already in the cache are not downloaded again. If all pages could be read, images that are no longer on the site are removed from the database and the cache;
- **Show the images** and **Without original** display its images in the list;
- **Search for originals** compares its images with the whole library again, for example after indexing more photos;
- **Remove** (two clicks to confirm) removes the site, its images and its cache. Your photos are not touched.

The **Show my photos published on the web** button shows all the photos of your library of which a copy was found on a site.

**Limits.** A site whose images are displayed only by JavaScript (some galleries) may look empty: PhotoDeepView only reads what the page contains. A password-protected page is not read. If `robots.txt` does not answer (server error), the site is not read at all, as the rule requires. For your safety, a page of a site cannot make PhotoDeepView contact a device on your local network (router, NAS, printer): only the site you gave can be on the local network. Only index your own sites, or sites you have permission to index.

## 3. Browsing and searching

The list on the left shows each photo with its thumbnail, its name and its full description. A label marks black-and-white (**B&W**) or toned (**Toned**, for example sepia) photos.

**List or grid.** The **☰ List** and **▦ Grid** buttons above the photos change the view. In the grid, only thumbnails appear, with the file name and the labels (B&W, search relevance). To read the description, hover over a thumbnail or open the record. The slider next to the buttons sets the thumbnail size, from 80 to 480 pixels. Above the usual size, PhotoDeepView computes sharper thumbnails, once per photo. Multiple selection (Shift or Cmd/Ctrl + click), right-click and the arrow keys work as in the list. Even with thousands of photos, only the visible thumbnails are loaded on screen. A thumbnail never shown before is computed from the original photo, which can take a moment on an external drive or a network share: the photos on screen always come first, and those you only scrolled past are not computed. The mode and size you choose are kept for next time.

**Order.** The list and the grid contain the whole database, with no limit. Records are read only for the rows shown, in batches of 200, and the file state ("Offline", "Missing") is checked only when a row is shown. The drop-down next to **Freeze view** chooses the order: **Capture date** (the default, most recent first; the file date is used if the photo has no capture date), **Folder** (alphabetical by full path) or **Indexing date** (the old order). The choice is remembered. Natural-language search keeps its relevance ranking. In list view, a line under each photo's name shows the information used by the chosen order: "Taken: …" (or "No capture date · file: …"), "Folder: …" or "Indexed on …". For photos indexed before version 2.11.1, the indexing date is the date their record was last updated.

![Grid view](../images/en/grille.png)

**Right-clicking a photo.** In the list or the grid, right-clicking a photo first offers:

- **Show in folder**: opens the Finder (Mac) or File Explorer (Windows) with the photo selected in its folder. If the file has disappeared but its folder exists, the folder opens.
- **Open file**: opens the photo with your computer's default application (Preview, Photos, Lightroom…). With several photos selected, the first ten open. Only recognised photo files are opened, never a program.

Then come the [AI analysis](#ai-analysis-right-click) submenu, export and deletion from the index, described below.

Type your search in the field at the top of the list, then press Enter or click **Search**. The search covers descriptions and the answers saved from the chat. It ignores accents: "foret" finds "forêt".

### Natural-language search

Can't remember the file name or the date? Just describe the photo in your own words, for example: "It's a woman with red hair, seen from behind". PhotoDeepView then offers the photos closest to your description, from the closest to the furthest. A blue label shows each photo's **relevance** compared with the best one: 100% for the first, then decreasing values, in list order.

![Natural-language search (French interface)](../images/recherche-langage-naturel.png)

- The **Natural language** switch next to the search field turns this mode on. It appears as soon as an embedding model is chosen (see below).
- The search compares the **meaning** of your sentence with that of each record: the whole description, and separately its "Keywords" line, which is more telling for a short question.
- It also takes **exact words** into account, in all their forms.
- **Phrases** count more: if the words follow each other in the record, the photo moves up.
- Linking words (the, a, is, with…) are ignored, as well as request phrases: "I'm looking for a photo of…", "show me…".
- Each element of your sentence is a **criterion** (subject, framing, place…). A photo that meets them all comes before a photo that meets only some: for "close-up of a face", a tight portrait comes before a dancer in a wide shot whose description only mentions her face.
- A few **synonyms** are added (face/portrait, close-up/tight shot, sea/ocean…).
- Photos too far from the best one are not offered.
- A **keywords** label marks a photo found only through words, without meaning comparison.
- If meaning-based search does not work (embedding model stopped or not found), an orange warning appears under the search field. Results then come from keywords only.

*The rules for word forms, phrases and synonyms are tuned for French. In English, the search by meaning (bge-m3 is multilingual) does most of the work.*

**Precision slider.** Next to the **Natural language** switch, a five-notch slider sets the precision, from **Broad** to **AI-verified**:

![Precision slider (French interface)](../images/curseur-precision.png)

| Notch | Photos offered |
|---|---|
| **Broad** | All photos close in meaning, even those that meet only some criteria or where the subject is only in the background. |
| **Balanced** (default) | The usual setting described below: criteria checked, subject-in-background photos removed or penalised. |
| **Precise** | All criteria appear in the essence of the record: its subject or keywords. A criterion mentioned only in passing is not enough: for "photographs of the sky", a woman "under a bright sky" is not kept. |
| **Very precise** | In addition, the main subject matches: "Main subject" line, start of the description or first keywords. |
| **AI-verified** | The AI model rereads **all** photos of the "Precise" notch, in batches of 25, and keeps only those it confirms (**✓ AI**). This takes a few seconds per batch, the first time only. Photos rejected by looking at the picture (**✗ image**) are removed. |

Changing notch does not run the search again (except the AI review, once): the result changes immediately, and the number of photos is shown under the slider. The chosen notch is remembered.

**Framing in descriptions.** The AI model states the framing in each new description: close-up, medium close-up, medium shot, wide shot or establishing shot. Searches like "close-up of a face" are therefore more reliable.

**The main subject counts more than the background.** For "photographs of the sky", a photo whose subject is the sky comes before a hiker photographed against a cloudy sky. Each new description ends with a "Main subject: …" line (for example "Main subject: hiker in the mountains"), just before the keywords. This line weighs heavily in the search. For older descriptions, the start of their first sentence serves as the subject. To add the real line, use **AI analysis › Description…** (section 4).

**Understanding the request (option, on by default).** Before searching, the AI model from the "AI model" tab analyses your sentence and extracts the main subject, the criteria, the exclusions ("without people") and the framing. The status line shows what it understood, for example: Understood: subject "sky", criteria "sky". It also fixes typos. This adds one to a few seconds per search; the same search is analysed only once per session. If the model does not answer, the search uses the usual rules and the status line says so. Setting: **Settings › Search › Understand the request with the AI model**.

**Elements seen in the picture count a lot.** If you ran the detailed content analysis (section 4a), the search also looks in the inventory of visible elements, with a strong weight: an inventory element was seen in the picture, whereas a description may not mention it. The main subject still comes first.

**All criteria count.** Photos that meet all the criteria come first. As soon as there are some, the others are offered only if their meaning is almost as close. A record that says the opposite of a criterion is removed.

**Refining with the AI model (option).** In **Settings › Search**, tick **Refine the ranking with the AI model**. The model from the "AI model" tab then rereads the 25 best results and puts first those that really match your description, marked **✓ AI**. The others follow, by relevance. It is more precise, but each search takes a few more seconds.

**Checking by looking at the pictures (option).** In **Settings › Search**, tick **Check the best results by looking at the pictures**. The vision model then looks at each of the 12 best photos, not only their description, and says whether it really matches. Those it confirms move to the top, marked **✓ image**. Those it rejects move to the end, marked **✗ image**. This is the most reliable, but takes a few seconds per photo.

**Quality depends on the embedding model.** Choose a **multilingual** model such as **bge-m3**: it understands English and French, so a question in English also finds photos described in French. The **Test** button warns you if a model seems to be English-only.

**What you need: an embedding model.** This small model turns a text into a series of numbers that represents its meaning. It can be the built-in **bge-m3**: download it in **File › Built-in AI models…** (section 1a). It can also be served by **Ollama**, **LM Studio** or another OpenAI-compatible server. In that case, the server downloads the model: a Hugging Face page address is not enough, you must first get the model into the server.

- **Ollama**: `ollama pull bge-m3` (multilingual, recommended).
- **LM Studio**: in the model search, look for "bge-m3" and download an embedding model (it appears under a name like `text-embedding-bge-m3`). If **Test** says a model does not compute embeddings, LM Studio is loading it as a chat model: take another version, for example the GGUF one.

**Model not loaded in LM Studio.** If LM Studio answers "No models loaded", the model is downloaded but not loaded in memory, and LM Studio's automatic loading ("Just-In-Time model loading", in the server settings) is off. PhotoDeepView then asks LM Studio to load the model itself, and tries again: the **Test** button says so. This requires **LM Studio 0.4 or later**, and the model name must be **exactly** the one LM Studio knows: pick it with **Refresh list** rather than typing it.

**"Failed to load LLM".** LM Studio tries to load the model as a chat model, not as an embedding model. This happens with some MLX versions of bge-m3. Download a **GGUF** version of an embedding model in LM Studio, or use Ollama (`ollama pull bge-m3`), then pick a model listed first.

Then choose the model in **Settings › Search**:

![Search settings (French interface)](../images/parametres-recherche.png)

1. Leave **Use the same server as the AI model** ticked, or untick it to enter another server or the built-in model (**Server type** "Built into PhotoDeepView"). For example, the vision model can run on Ollama and the embedding model on LM Studio.
2. Click **Refresh list**. All the server's models are offered. Those recognised as embedding models are listed first.
3. Choose the model, or type its exact name, then click **Test**. A message confirms that it works, or explains why not.
4. Click **Save**.

Choose "Off" to keep keyword search only. If the model does not answer at search time, the search uses keywords and the status line says so. If you change models, all records are prepared again.

**Preparation.** Each record must be "prepared" once for natural-language search. This is automatic: after each indexing, and before each search for new or changed records. The status line shows the progress. For a large library already indexed, the first preparation can take a few minutes. You can start it in advance with **File › Prepare natural-language search**.

### Advanced search

The **Advanced search** button, above the list on the right, adds **technical criteria** to the search, classic or natural-language:

![Advanced search](../images/en/recherche-avancee.png)

- **Camera** and **lens**: part of the name is enough ("x-t5", "canon r5", "56mm", "24-70"); the cameras and lenses in the database are suggested as you type;
- **Focal length** (mm), **aperture** (f/), **ISO** and **shutter speed**: from… to…, either bound is enough. Speed in seconds or as a fraction: "1/1000" (the fastest) to "1/30" (the slowest), or "2" for 2 seconds;
- **Shot from… to…**: "2026", "2026-05" or "2026-05-01";
- **Orientation** (landscape, portrait, square) and **format** (1:1, 5:4, 4:3, 3:2, 16:9, panorama), taking the camera's EXIF orientation into account;
- **Faces**: with faces, no face (among the photos where faces have been searched), or with a named person;
- **File**: available, drive offline, moved or missing (see [section 8f](#8f-external-drives-and-missing-files)).

**Apply** runs the search again; **Clear criteria** removes them. While criteria are active, the button changes colour and summarises them ("Criteria: x-t5 · 50 – 60 mm · portrait"). The search box can stay empty: the list then shows all the photos that meet the criteria.

**Typing criteria in the search.** Technical criteria written unambiguously are recognised directly in the box: `85 mm` or `85mm`, `24-70mm`, `f/1.8` or `f1.8`, `ISO 3200`, `ISO 3200+` (3200 and above), `ISO 100-400`, `1/1000 s`, `30 s`, `portrait format` (or `landscape format`, `square format`, `panoramic photos`) and `3:2`. The rest of the sentence is searched as usual: `portrait woman 85mm f/1.8` looks for "portrait woman" among photos taken at 85 mm and f/1.8. The word "portrait" alone remains a subject; only `portrait format` means the orientation. A file name such as `DSCF2345` is never mistaken for a criterion.

These values come from the EXIF metadata. Photos indexed before 2.6 benefit at once: they are taken from the metadata already stored, without reading the files again. A **smart collection** also saves the technical criteria.

### Filter language

For precise, repeatable searches, start the search with a **question mark** `?`. What follows is a **filter query**: a list of conditions on metadata, people, keywords, folders or file state, which PhotoDeepView checks and then applies exactly, without AI. Example:

```
? person:Marie and rating>=4
```

shows the photos where Marie was recognised and that have at least 4 stars.

![Filter query](../images/en/requete-filtres.png)

The words of the language are those of the interface language (in English: `person`, `lens`, `and`, `or`, `not`, `sort`…). When the interface is in French, the French words (`personne`, `objectif`, `et`, `ou`, `pas`, `tri`…) are accepted too, and the English words are accepted whatever the interface language. Capitals and accents do not matter: `YEAR=2026` is the same as `year=2026`.

#### One condition

A condition is written **field**, **operator**, **value**, with no space around the operator:

| Operator | Meaning | Example |
|---|---|---|
| `:` | matches (text: contains; number: equals) | `lens:85`, `iso:3200` |
| `=` | is exactly | `person=Marie`, `year=2026` |
| `!=` | is not | `type!=raw` |
| `<` `>` `<=` `>=` | smaller, greater… (numbers and dates) | `focal<35`, `date>=2026-05` |
| `~` | contains (text) | `description~"sunset"` |

- **Quotation marks**: a value that contains spaces or signs of the language goes in quotation marks: `camera:"Z 8"`, `person:"Anne-Marie Dupont"`. For a quotation mark inside the value, double it: `name:"photo ""final"""`.
- **Any value**: `*` means "has a value". `person:*` = at least one named person; `not keyword:*` = no keyword.
- Texts are compared regardless of capitals and accents: `camera:xt5`, `camera:x-t5` and `camera:X-T5`… search the camera name.

#### Combining conditions

| Written | Word | Meaning |
|---|---|---|
| (space) or `&&` | `and` | both conditions |
| `\|\|` | `or` | one or the other |
| `!` | `not` | the opposite of the next condition |
| `( … )` | | groups conditions |

Two conditions separated by a simple space are joined by **and**. `and` comes before `or`: `a or b and c` reads `a or (b and c)`; use parentheses when in doubt.

#### Sorting

`sort:field+` (ascending) or `sort:field-` (descending), at the end of the query. Sort fields: `date`, `name`, `rating`, `iso`, `focal`, `aperture`, `shutter`, `faces`, `width`. Photos with no value always come last. With no sort, the most recently indexed photos come first.

#### The fields

| Field (synonyms) | Type | Examples |
|---|---|---|
| `camera` (`body`) | text: make and model | `camera:"Z 8"`, `camera:fujifilm` |
| `lens` | text: model, focal length | `lens:56mm`, `lens:"24-70"` |
| `focal` (`focallength`) | number (mm) | `focal:85`, `focal<35`, `focal>=200mm` |
| `focal35` (`equivalent`) | number (mm, 35 mm equivalent) | `focal35:50` |
| `aperture` (`fnumber`) | number | `aperture<=2.8`, `aperture:f/1.8` |
| `iso` | number | `iso>=3200`, `iso:100` |
| `shutter` (`speed`, `exposure`) | duration | `shutter<=1/1000`, `shutter>=1s` |
| `rating` (`stars`) | 0 to 5 | `rating>=4`, `rating=0` |
| `label` (`colorlabel`) | text: colour label | `label:red` |
| `width`, `height` | pixels | `width>=6000` |
| `orientation` | `landscape`, `portrait`, `square`, `panorama` | `orientation:portrait` |
| `ratio` (`aspect`) | proportions | `ratio:3:2`, `ratio:16:9`, `ratio:panorama` |
| `date` (`taken`) | day, month or year taken | `date:2026-05`, `date>=2025-12-24` |
| `year` | year taken | `year=2026`, `year<2020` |
| `month` | 1 to 12 or its name | `month:july`, `month>=6` |
| `person` (`who`) | name of a recognised person | `person:Marie`, `person:*` |
| `faces` | number of faces | `faces>=3`, `faces=0` |
| `keyword` (`tag`) | keyword (sub-keywords included) | `keyword:Travel`, `keyword~ital` |
| `series` | series or project | `series:"Expo 2026"` |
| `catalog` (`lightroom`) | Lightroom catalog | `catalog:Weddings`, `catalog:*` |
| `folder` (`location`) | folder, subfolders included | `folder:"D:\Photos\2026"`, `folder~holidays` |
| `name` (`file`, `filename`) | file name | `name:DSCF`, `name=IMG_0001.JPG` |
| `type` | `raw`, `jpeg` (`jpg`), `heic` (`heif`), `other` | `type:raw` |
| `state` (`status`) | `available` (`online`), `offline`, `moved`, `missing` | `state:offline` |
| `description` | text of the description | `description~"straw hat"` |
| `elements` (`content`) | elements spotted by the AI ([section 4a](#4a-detailed-content-analysis)) | `elements:bicycle` |
| `described` | `yes`, `no`: described by the AI | `described:no` |
| `edited` | `yes`, `no`: record corrected by hand | `edited:yes` |
| `gps` (`geotagged`) | `yes`, `no`: GPS coordinates | `gps:no` |
| `model` | AI model that wrote the description | `model:qwen`, `model!="gemma-3-27b"` |
| `proposal` | `yes`, `no`: a new description waiting to be compared ([section 4](#compare-descriptions-between-models)) | `proposal:yes` |
| `nature` (`kind`) | `photo` (`photograph`), `illustration` (`graphic`), `drawing` (`painting`), `screenshot`, `document` (`scan`), `ai` (`generated`), `unknown` ([section 4](#photo-illustration-or-drawing-the-kind-of-image)) | `nature:photo`, `not nature:photo` |

`person:` and `keyword:` ask for the exact name (regardless of capitals and accents); use `~` for part of the name: `person~mar` finds Marie and Martin. `keyword:Travel` also finds the photos of sub-keywords ("Travel › Italy"). The values `landscape` and `portrait` also accept `horizontal` and `vertical`; `yes` and `no` also accept `true` and `false`.

#### Simple examples

| Query | What it shows |
|---|---|
| `? rating>=4` | photos with 4 or 5 stars |
| `? person:Marie` | photos where Marie is recognised |
| `? lens:85` | photos taken with a lens whose name contains "85" |
| `? iso>=6400` | high-sensitivity photos |
| `? year=2025` | photos taken in 2025 |
| `? type:raw` | RAW files |
| `? described:no` | photos not yet described by the AI |
| `? gps:no` | photos with no GPS coordinates |
| `? nature:photo` | real photos only, without illustrations, drawings, screenshots or AI images |
| `? state:missing` | photos whose original is no longer in its place |
| `? faces=0 sort:date-` | photos with no face, most recent first |

#### More complex examples

| Query | What it shows |
|---|---|
| `? lens:85mm and iso>=3200` | portraits at 85 mm in low light |
| `? person:Marie and rating>=4 not keyword:wedding` | Marie's best photos, weddings excluded |
| `? camera:"Z 8" and (focal<35 or orientation:landscape) sort:date-` | wide-angle or landscape photos taken with the Nikon Z 8, most recent first |
| `? faces>=1 and not person:*` | photos with faces that no name identifies yet: ideal for the People window |
| `? date>=2026-06 and date<=2026-08 and keyword:Italy and rating>=3` | the best of summer 2026 in Italy |
| `? (person:Marie or person:Paul) and not faces>2` | Marie or Paul, without group photos |
| `? state:offline and type:raw and year<2020` | old RAW files left on an unplugged drive |
| `? folder~holidays and not series:* sort:name+` | photos from holiday folders not yet sorted into a series, by name |
| `? catalog:* and described:no` | photos from a Lightroom catalog that are still waiting for their description |
| `? orientation:portrait and ratio:4:5 and rating=5` | 5-star vertical 4:5 photos, ready for Instagram |
| `? month:december and description~"snow"` | December photos whose description mentions snow |
| `? aperture<=1.8 and shutter<=1/2000 sort:aperture+` | wide-aperture, fast-shutter photos, from the widest to the least wide |
| `? (nature:ai or nature:illustration) and not type:raw` | AI-generated images and illustrations mixed in with the photos |

#### Combining with natural-language search

After a vertical bar `|`, write an ordinary search: it only covers the photos that meet the filters.

```
? year=2026 and person:Léa | children playing on the beach
```

searches for "children playing on the beach", in natural language if it is turned on, among the 2026 photos where Léa is recognised. A double bar `||` remains the "or" of the filter language. The **Advanced search** criteria are added to the filters when they are active.

#### Assisted typing and help

- While you type, a list suggests the **fields**, the **words of the language** and the **known values** from the database (names of people, cameras, lenses, keywords, series, catalogs, folders); ↑ and ↓ choose, **Tab** or **Enter** inserts, **Esc** closes the list.
- An error is shown under the box, with the place at fault: `iso>=lots` gives "A number is expected" and the line suggests an example. The query is not run while it contains an error.
- The **?** button in the box opens the help: ready-to-try examples (**Try** button), the operators and the list of fields.

![Assisted typing](../images/en/auto-completion.png)

![Filter language help](../images/en/aide-filtres.png)

#### My queries

The **★** button on the right of the search box keeps your queries:

- **Save the query shown…** gives it a name ("Marie's best"). A name already in use is replaced.
- Each saved query has its own submenu: **Show photos** runs it again, **Make it a smart collection** turns it into a [collection](#smart-collections), **Add to the AI description priorities** turns it into a rule of the [description priorities](#ai-description-priorities), **Delete the query** erases it.

![My queries](../images/en/mes-requetes.png)

Queries are saved in a form that does not depend on the language: switch the interface to French and `person:Marie and rating>=4` is shown as `personne:Marie et note>=4`. They are part of the [human work backup](#human-work-backup). An AI priority rule can also contain a filter query directly (the **Filter query** field of the rule).

#### Security

A filter query can only **read** the database, never change it:

- it is fully parsed and checked before being run: only the fields, operators and words listed above are accepted, and each value must have the right type (a number for `iso`, a date for `date`…);
- values are never inserted into a database command: they are passed separately, as plain data. Typing `name:"'; DROP TABLE photos; --"` simply looks for a file with that name;
- the query runs on a **read-only** connection;
- a query is limited to 1000 characters, 40 conditions and 8 levels of parentheses; it is stopped after 5 seconds and returns at most 100,000 photos;
- saved queries, and those of a collection, a priority rule or an imported backup, are checked again each time they are loaded; an invalid query is ignored.

There is no "SQL" mode: you cannot write a direct command for the database.

### Filtering by location

When you index several folders or drives (for example `C:\Photos` and `G:\Archives`), or a website, the **Locations** button above the list, on the right, chooses whose photos are shown. It opens a list with one box per location: each folder of the folder list (📁), each website (🌐) and, if there are any, **Other locations** (photos from a folder removed from the list, or from a database that came from another computer). Each line shows its number of photos, and **offline** when the drive is not connected.

- Untick a location to hide its photos: untick `G:\Archives` to see only the photos of `C:\Photos`.
- **only**, on the right of a line, keeps just that location.
- **Show all** ticks everything.

![Locations filter](../images/en/filtre-emplacements.png)

The button reads "Locations: 1 of 3" and changes colour while a filter is active. The filter applies immediately to classic search and natural-language search (without running the AI again), to similar photos and to the lists shown by the other windows (colour, timeline, people, series…), which say how many photos it hides. A **smart collection** also saves the filter: for example "Beaches" limited to drive C. When the application starts, all boxes are ticked.

### Smart collections

A collection is a **search saved under a name**, for example "Black and white nudes" or "Fuji 2025".
- **Create**: run a search, natural-language or classic, then click **Save…** next to "Collections" and give it a name. The collection keeps the text, the search type, the chosen precision, the **Locations** filter (if a box is unticked) and the **advanced search** criteria.
- **Open**: choose it in the **Collections** list. The search is run again each time, so the collection **updates itself** with the photos indexed, described or analysed since.
- **Change**: open it, change the search, then save it under the same name. The search is replaced.
- **Delete**: choose it, then click **✕**. Only the saved search is deleted, never the photos.

Collections are saved in the open database: each database has its own.

### Keyword search

Turn off the **Natural language** switch to get the classic search. It filters the list **as you type**: no need to press Enter.

- **File name and path**: type any part of the name or folder. `3548` finds `_DSF3548.RAF`, so does `DSF35`, and `Summer 2024` finds the photos in that folder. The camera is searched too.
- **Description, keywords, visible elements and chat answers**: type the start of a word. `churc` finds "church".
- **Several words**: each word must be found in the photo. Example: `beach sunset`, or `2024 dog`.
- Accents and capitals do not matter.
- The number of photos found appears under the field. The list contains all the photos found, with no limit: records are read only for the rows shown, in batches of 200.
- The **✕** button in the field clears the search and shows the whole database again. An empty field also shows the whole database.

In natural language, the search only starts with **Enter** or the **Search** button, because it puts the AI models to work. Emptying the field shows the whole database again.

## 3a. Full-screen viewer and slideshow

To look at your photos in large, **double-click** a photo in the list or grid, press **Enter**, or right-click › **View full screen**. For a slideshow, choose right-click › **Start slideshow**, or **File › Slideshow…**.

The viewer goes through **the list shown** (the result of the current search or collection), starting from the selected photo. It shows the original photo reduced to the size of the screen (for a RAW file, the camera's large JPEG preview), with the name, date, camera and description at the top left.

| Key | Action |
|---|---|
| **→** or **←** (or left click, right click on the picture) | next or previous photo |
| **Space** | start or pause the slideshow |
| **I** | show or hide the information |
| **F** | full screen or window |
| **Home**, **End** | first or last photo |
| **Esc** | close |

The bar at the bottom of the screen repeats these commands and sets **how long each photo is shown** in the slideshow (2 to 60 seconds, 5 by default; the choice is remembered). During the slideshow, it hides after a few seconds and comes back as soon as you move the mouse. After the last photo, the slideshow starts again from the beginning.

The viewer only reads: photos are never modified.

![Viewer](../images/en/visionneuse.png)

## 3b. Searching by image

To find photos that **look like** another one, by composition, light or mood, without having to describe them:

- **Right-click a photo › Similar photos**: the selected photo is the reference.
- **File › Search by image…**: choose an image file, whether it is in the database or not (a photo someone sent you, a scanned print, an inspiration picture).
- **Drag an image** from the Finder, Explorer or another program and drop it on the photo list.

The list then shows the 200 most similar photos, closest first, with their resemblance as a percentage. A purple banner recalls the reference photo and lets you choose **what counts**:

| Mode | Mainly compares |
|---|---|
| **Overall** (default) | a bit of everything: colours, composition, light, texture and, if natural-language search is ready, the subject described by the AI |
| **Composition** | where the light and dark masses are, and the format (horizon, subject in the centre or on the side, portrait or landscape) |
| **Light** | exposure, contrast and the spread of tones (a light, soft photo or a dark, contrasty one) |
| **Colours and mood** | the palette (hues, saturation, black and white) and the light |
| **Subject (descriptions)** | only what the AI descriptions say, whatever the picture looks like |

The banner's **✕** button (or the one in the search field) shows the whole database again. A new keyword or natural-language search also leaves search by image. All the usual actions work on the results: record, viewer, export, right-click.

**Everything happens on the computer.** Visual resemblance does not use AI: for each photo, PhotoDeepView computes a **visual signature** (colour distribution, an 8 × 8 map of the picture, tone histogram, direction and density of edges), together with the duplicate fingerprint. An image you choose or drop is only read: it is neither copied nor added to the database. **Subject** mode only works with a photo from the database that has been described, and natural-language search must be prepared (section 3).

**Photos indexed before version 1.4.** They have no visual signature yet and cannot be suggested: the banner shows how many there are and offers **Compute now**. The computation runs in the background, without AI, with the usual banner (Pause, Stop), then the list updates. The **Compute missing fingerprints** button in the duplicates window and a new indexing compute them too.

![Photos similar to a reference photo](../images/en/photos-semblables.png)

## 3c. Searching by colour

To find photos where a **colour dominates** (the blue of a summer sky, autumn tones, a white background): **File › Search by colour…**.

![Search by colour](../images/en/recherche-couleur.png)

- **Click a swatch** in the palette (red, orange, yellow, light green, green, turquoise, sky blue, blue, navy blue, purple, pink, brown, beige, white, grey, black): the search starts immediately.
- Or **type a #RRGGBB code** in "Colour code:", then click **Search** (or press Enter).
- The **minimum share** slider (5 to 60 %, 15 % by default) sets the minimum part of the image the colour must cover: the higher it is, the more the colour has to dominate.

The photos found appear in the main window's list (summary "colour …"), sorted by decreasing share. Each one carries a **"NN %"** badge: the share of the image covered by that colour. Close colours count too (the distance is measured the way the eye perceives it, in the CIELAB space). All the usual actions remain available on the results: record, viewer, export, right-click.

![Photos where the colour dominates](../images/en/resultats-couleur.png)

**Everything happens on your computer.** Dominant colours (up to 6 per photo, with their share) are measured without AI, on the reduced image, during indexing, together with the visual fingerprint. Nothing is sent anywhere.

**Photos indexed before version 1.8.** They do not have their colours yet: the window shows how many and offers **Compute now**. It is the same computation as the fingerprints for duplicates (section 8a): it runs in the background, and the "Compute now" button of the duplicates window completes it too.

## 3d. Timeline

To see **how many photos** you took, year after year, and to browse through time: **File › Timeline…**.

![Timeline](../images/en/frise.png)

- The bar chart shows the number of photos **per year**. Empty years between the first and the last are kept, so that gaps show.
- **Click a bar** to see the **months** of that year, then a month to see its **days**. Clicking a day shows its photos in the main window.
- **Double-click a bar** (year, month or day) to show its photos in the main window, oldest first.
- **↑ Level up** goes up one level; **Show the period** shows the photos of the whole year or month displayed; **Undated: N** shows the photos that have no shooting date.
- Hover over a bar to read "period: N photo(s)".

Dates are the shooting dates, at the camera's clock time. The timeline is read-only: it changes nothing.

## 4. A photo's record

Click a photo to open its record (**Record** tab). It shows:

- a preview of the picture and its path;
- the **rendering**: Colour, Black and white or Toned (tinted monochrome);
- the **kind** of image: Photo, Illustration, Drawing or painting, Screenshot, Scanned document or AI-generated image (see below);
- the **description**, with the **model** that wrote it, the date and the **prompt** used;
- the capture date, the camera, the latitude and the longitude;
- the **Lightroom catalogs** that contain the photo (see section 6);
- the **answers saved from the chat**, each with its model, date and prompt.

![A photo's record (French interface)](../images/fiche.png)

The **Colours:** row shows the photo's dominant colours as round swatches; hover over one to read its code and its share of the image.

All these fields can be edited: correct them, then click **Save record**. Your changes are kept by later indexing. Chat answers can also be corrected or deleted.

**Model and prompt.** Under the description, the record says which model wrote it, when, and the prompt (the instruction) it was sent. If you edited the record by hand afterwards, a note says so. For descriptions written before the version that saves the prompt, the prompt is shown as "not recorded".

### AI analysis (right-click)

Select one or more photos in the list (Cmd/Ctrl or Shift + click), right-click, then open **AI analysis**:

| Command | What it does |
|---|---|
| **Description…** | writes or rewrites the description |
| **Detailed content…** | lists the visible elements ([section 4a](#4a-detailed-content-analysis)) |
| **Description + detailed content…** | does both, one after the other |
| **Compare with the current model…** | proposes new descriptions without replacing anything ([below](#compare-descriptions-between-models)) |
| **Restore the previous version…** | undoes the last analysis of the chosen photos |
| **Describe photos without description first** | describes these photos before the others |

The photos may or may not be described already.

![AI analysis](../images/en/analyse-ia.png)

**The window.** It shows what already exists and which model made it. You then choose:

- **The model to use**: the one from Settings is offered first, then the other models of the main server and the installed built-in models. This choice does not change your Settings.
- **The photos to process**: **Only what is missing or comes from another model** (offered when useful) or **Update everything**.

Then click **Start**.

**Several AI servers.** Only the chosen model works. If it is set up on several servers, they share the photos. Servers with different models only work together if you choose **All servers in parallel**.

- The description uses the prompt from **Settings › Prompts** (section 10). The prompt, the model and the date are saved in the record. Chat answers and other fields do not change.
- **What you corrected by hand is protected.** To replace it too, tick **Also replace what was corrected by hand** (unticked at first).
- Follow the analysis in the blue banner. **Pause** and **Stop** remain available; photos already processed are saved.
- If you edit and save a record while the model is describing it, your change wins: the model's answer is ignored for that photo.

**Restoring the previous version.** The replaced description or detailed content is kept (5 versions at most per photo). **AI analysis › Restore the previous version…** puts back the version from before the last analysis, both together if they were redone together. The current version is kept too: the same command puts it back.

To try a **different model** without losing the descriptions in place, use the comparison below instead.

### Compare descriptions between models

Switching from one AI model to another (for example from `qwen3-vl-8b` to a larger one)? Before describing everything again, see what the new model would write, photo by photo, and keep only what is better. **File › Compare descriptions between models…** (or right-click photos › **Compare with the current model…**) opens the comparison window.

![Comparing descriptions](../images/en/comparer-descriptions.png)

1. **Choose the photos.** The top of the window shows the current model (Settings › AI model). The **Photos to compare** list offers: the photos **described by a model other than** the current one, the **selected photos**, the **photos shown** (the result of a search or of a [filter query](#filter-language), for example `? model:llava and rating>=4`), or the photos described by a specific model. Only photos that are already described count. Records **edited by hand** are left out, unless you tick **Include records edited by hand**.
2. **Write the proposals.** The current model describes these photos, like an indexing (followed in the main window, with **Pause** and **Stop**). Its answers are kept as **proposals**: **no record is changed**. An answer identical to the current description is ignored.
3. **Compare.** Each proposal appears in the list, with the percentage of text in common and the two models; sort by **Most different first** or by name. On the right: the thumbnail, the **current description** (removed text struck through on a red background) and the **proposal** (added text on a green background), side by side.
4. **Choose.** For one photo: **Take the new one** or **Keep the old one**. In a batch: check some proposals (**Check all**, **Check the records not edited by hand**), then **Take the new ones (checked)** or **Keep the old ones (checked)**.

**Your validated results are protected:**

- a record **edited by hand** is **never replaced in a batch**: it is flagged "edited by hand" and can only be replaced one at a time, after confirmation (your other corrections, date, camera, location, are kept);
- if the description has changed since the proposal (correction, new description, chat), the proposal is marked **outdated** and can no longer be taken;
- each replaced description is kept in a **history** (the last 5 per photo): **Revert** puts back the last replaced batch (accepted here, or redone with **AI analysis › Description…**), then the one before, and so on. A record edited since is left untouched.

Proposals wait from one session to the next. In the filter language, `proposal:yes` shows the photos that have one, and `model:qwen` those whose description comes from a given model. After a model change in Settings, the status line tells you how many photos were described by another model.

**The rendering (colour or black and white)** is detected automatically by analysing the colours of the picture. If the detection is wrong, choose the right value in the "Rendering" list and save.

### Photo, illustration or drawing: the kind of image

PhotoDeepView tells a **real photo** from an image of another origin: **Illustration** (graphic design, digital drawing, logo), **Drawing or painting** (made by hand), **Screenshot**, **Scanned document** and **AI-generated image**. When nothing settles it, the kind stays **Unknown**. A badge shows it at the top of the record, next to the rendering.

Three clues are combined, from the most reliable to the finest:

1. **The metadata**, during the quick pass, without AI. A photo almost always has a **camera in the EXIF data** (make, model, shutter speed, aperture, ISO); a **RAW file** is always a photo. The **IPTC source type** and the **C2PA signature** (Content Credentials) set by Adobe Firefly, Photoshop, ChatGPT or some cameras say whether the image was generated by AI. The **creator software** often gives away the origin: Procreate, Illustrator, Inkscape, Krita (illustration), Rebelle, ArtRage (painting), Midjourney, Stable Diffusion (AI image), scanner software (document). A file name such as "Screenshot..." or "Capture d'écran...", or a PNG with no camera at the exact size of a screen, points to a screenshot.
2. **The AI model**, during the description. The prompt asks it to add a last line "NATURE:": photo, illustration, drawing (drawing or painting), screenshot, document or ai. This line is removed from the saved description. It is the only clue that recognises a photo whose EXIF data was erased, or a scanned drawing. A custom prompt gets this request automatically (unless it already contains "NATURE:").
3. **A local analysis of the image**, without AI: drawings and graphics have flat areas of colour and few shades, a document page is light with dark strokes, a photo has many shades. It is the weakest clue: it only counts when the others say nothing.

The surest clue wins, and confidence rises when two clues agree. Under the record fields, a line gives the chosen kind, its confidence and its reason, for example "Photo · 85% · metadata: camera in the EXIF data (FUJIFILM X-T5)". A camera in the EXIF data wins over the model's opinion: a photo of a painting stays a photo.

**Correcting.** Choose another value in the **Kind** list, then **Save record**: your choice is kept, even after a new indexing or a new description, and is part of the [human work backup](#human-work-backup). As long as you have not chosen anything, the list shows **Automatic** followed by the detected kind, for example "Automatic (Photo)". Choosing **Automatic** gives control back to the clues.

**Undetermined kind.** A photo with no camera in the EXIF data, no known software and no AI description yet stays "undetermined": the quick pass does not reread the images of photos already indexed. At startup, PhotoDeepView offers once to analyse these images (reduced version, files not changed): **Analyse now**, **Later** (asked again at the next startup) or **Don't suggest again**. The same analysis can be started at any time with **File › Work out the kind of photos (image analysis)…**. An image with no clear clue after the analysis stays "undetermined" and is not analysed again.

**Photos already indexed.** At startup, PhotoDeepView classifies photos indexed before version 2.10 in the background, from the metadata already stored in the database. No file is read again and there is nothing to restart. The local image analysis only runs for new or changed photos, and the AI model's clue arrives with new descriptions.

**Searching.** In the [filter language](#filter-language), `? nature:photo` shows the real photos and `? not nature:photo` everything else; the values are `photo`, `illustration`, `drawing` (or `painting`), `screenshot`, `document`, `ai` and `unknown`. The field also works in the [AI description priorities](#ai-description-priorities) (for example "Describe the real photos first") and the **Image kind** attribute (group Other) in exports.

**Right-click on a photo** also offers **Show in folder** (opens the Finder or Explorer with the file selected) and **Open file** (opens it in your usual photo app). See section 3.

## 4a. Detailed content analysis

The description tells the story of the photo in a few sentences. It does not always mention every detail: a description of an artistic nude may speak of "a woman lying down" without naming the visible parts of the body. **Detailed content analysis** asks the vision model to make an **inventory of everything visible**, sorted by category:

| Category | Examples |
|---|---|
| People | woman, man, child, couple, crowd, passers-by |
| Body | face, eyes, mouth, hair, hands, back, legs, feet, breasts |
| Clothing and accessories | hat, dress, glasses, jewellery, or "nude" |
| Animals | cat, dog, bird |
| Objects | phone, book, bicycle, table |
| Nature and sky | sky, clouds, sun, moon, mountain, trees, sea |
| Place and architecture | street, beach, studio, church, indoors |
| Vehicles | car, boat, bicycle |
| Other | text, sign, reflection, shadow |

**Running the analysis.**
- **On a few photos**: select them in the list, right-click, then **AI analysis › Detailed content…**. The window lets you choose the model, including to redo existing detailed content ([section 4](#ai-analysis-right-click)).
- **On the whole database**: **File › Analyse the content of the whole database…**. Only photos that have no inventory yet are processed: after a stop, the same command picks up where it left off.
- **During indexing**: tick the option in **Settings › AI model** (section 10).

The analysis runs in the background and is followed in the blue banner at the top of the window (section 2). Count roughly the time of one description per photo. It carries on to the end, even if you search or open records meanwhile: only **Pause** and **Stop** interrupt it, and photos already analysed stay saved. At the end, natural-language search is updated automatically.

**Which image is sent to the model?** Never the list thumbnail. PhotoDeepView starts from the original photo, turns it the right way up, and reduces it to **1536 pixels on the long side** by default (adjustable in **Settings › AI model**, from 512 to 4096, or next to the indexing button). For a RAW file, it is the largest JPEG preview saved by the camera, at full size. It is the same image as for the description and the chat.

**The analysis prompt.** The instruction sent to the model can be edited in **Settings › Prompts** (section 10), block **Detailed analysis prompt (visible elements)**. Since version 1.9.3, the default prompt explains the context (private catalogue of a professional photographer, artistic photos including nudes of adults, used only to find the images: exact and complete description, without censorship). In "Body", it asks to name precisely breasts, nipples, buttocks, pubis and genitals (female or male) when visible, without vague words such as "torso", "bust" or "silhouette". In "Clothing", it asks to state "fully nude" or "partly nude" and what is bare ("bare breasts", "bare buttocks"). Elements are still stored in French. The full prompt sent is saved with each analysis. To apply a new prompt to photos already analysed, select them, right-click, then **AI analysis › Detailed content…**: the whole-database command only handles photos not yet analysed.

**If a photo fails.** The model must answer with a short list: at most 12 elements per category, without repetition. PhotoDeepView also limits the length of its answer, so that a model that starts repeating the same list stops quickly. A cut-off answer is still read, keeping the elements already written. A photo is never analysed in a loop:
- if the model does not answer in time, it is retried at most three times;
- if its answer cannot be read or the three tries fail, it is marked "analysis failed" and the task moves on to the next one.

The banner shows the current photo ("Photo 12 of 227"), the try number and the number of failures. The record gives the reason for the failure. **Analyse the content of the whole database** does not retry failed photos. To try again, select them, right-click, then **AI analysis › Detailed content…**.

**In the record.** The inventory appears under the description, in the **Visible elements** field, one line per category: "Body: face, hands, breasts". The model and date of the analysis are shown underneath. You can correct it: add, remove or rename elements, keeping one line per category and commas between elements (a line without ":" goes into "Other"), then click **Save record**. The note "corrected by hand" then appears.

**Your corrections are protected.** A new analysis does not replace an inventory corrected by hand, unless you ask for it: in the **AI analysis** window, tick **Also replace what was corrected by hand**. If you correct an inventory while the model is analysing it, your correction always wins. The analysis never changes the description.

> The elements themselves are written by the model in the description language (section 10). Category names follow the interface language.

## 5. Metadata

The **Metadata** tab lists all the information read from the file (EXIF, IPTC, XMP, GPS…), in three columns: group, tag and value. It is read-only, because it reflects the content of the file.

![Sorted and filtered metadata (French interface)](../images/metadonnees.png)

- **Sort**: click the **Group**, **Tag** or **Value** header. A second click reverses the order (▲ ascending, ▼ descending). Numbers are sorted in natural order (3, 20, 100).
- **Filter**: type one or more words in the field above the table. Only rows that contain all these words (in any column) stay shown. Case and accents are ignored.
- **A single group**: choose it in the list to the right of the filter (for example "GPS").
- **Clear filter** resets everything. The counter shows how many tags are shown out of the total.

The chosen sort and group stay active when you move from one photo to another.

## 6. The Lightroom link

If you use Lightroom Classic, enter in **Settings › Lightroom** the folder that contains your `.lrcat` catalogs. At the next indexing, each record shows the catalogs that contain the photo.

Catalogs are read **read-only**. If Lightroom is open, PhotoDeepView reads a temporary copy.

**Matching by file name.** A catalog often contains the RAW files, while the indexed file is an exported JPEG. PhotoDeepView therefore looks for:

1. the same file (same path);
2. otherwise, the same file name without the extension. Case and common export suffixes are ignored (`-Edit`, `-Modifier`, `-HDR`, `-2`, ` (1)`…). So `_DSF1057.jpg` is linked to `_DSF1057.RAF`.

Since the same name can come back from one year to the next, the capture date (within 2 seconds) and the camera confirm the link. The record shows the level of certainty:

| Level | Meaning |
|---|---|
| **same file** | the path is identical |
| **certain** | same name and same capture date |
| **probable** | same name, but one of the two dates is unknown |

If the date or the camera differs, no link is created.

**Catalog created on the other system.** If a catalog was made on Windows and you index on a Mac (or the other way round), declare the drive mappings in **Settings › Lightroom**, one per line, for example `D:\Photos => /Volumes/Photos`.

## 7. Talking to the model (Chat)

The **Chat** tab lets you ask the model all kinds of questions about a photo, for example: "Give me an artistic critique of IMG3456.jpg" or "In which country was this photo taken?".

![Chat (French interface)](../images/chat.png)

- The photo concerned is the one selected in the list, or the one whose file name you quote in the message. If several photos have that name, choose the right one in the list.
- The conversation can go on over several messages: the model keeps the thread.
- **Stop** interrupts an answer in progress.

**Nothing is saved without your agreement.** After each answer, you can correct it, give it a title (for example "Artistic critique"), then click **Save to database**, or **Ignore**. Saved answers appear in the record, with the model used, the date and your message (the prompt). Search finds them.

**Off-topic questions.** The model knows it is PhotoDeepView's photo assistant. It answers anything about the photo or photography: content, place, country, people, composition, light, technique, critique, title, caption, keywords, editing, history or culture linked to the picture. A question with no connection at all, such as "What is the capital of Switzerland?" about a beach photo, gets a short answer marked **off topic**. That answer cannot be saved and does not stay in the conversation. When in doubt, the model answers normally. This sorting depends on the model: a small model can be wrong either way.

## 8. Deleting photos from the index

Select one or more photos in the list (Shift or Cmd/Ctrl + click), then press the **Delete** key or right-click.

![Deletion (French interface)](../images/suppression.png)

Two choices:

- **Delete from index**: the photos leave the list and go to the database **trash**. They also come back if you index their folder again.
- **Delete and stop indexing**: same thing, and the files are added to the exclusion list. They will be skipped by future indexing.

**Photo files are never deleted from the disk.** Deletion only concerns the database records, and it can be undone for 30 days.

The exclusion list can be viewed and edited in **Settings › Exclusions** (section 10).

### The trash

A photo deleted from the index is not lost right away: **File › Trash…** keeps it with **its whole record** (description, corrections, inventory, chat answers, keywords, named faces, series, prints and sales, publication texts, translations) for **30 days**, then erases it from the database. The period can be set in the window (1 to 365 days).

![The trash](../images/en/corbeille.png)

- **Restore** puts the chosen photos back as they were, in their place in the series. If a photo has been indexed again in the meantime, its human work (corrections, names, keywords…) is reapplied to the new record, and it is removed from the exclusions.
- **Delete permanently…** and **Empty the trash…** erase the records from the database, after confirmation. A [human work backup](#human-work-backup) can still reapply them if the photos are indexed again.

Neither moving to the trash nor permanent deletion touches the photo files.

## 8a. Duplicates and similar photos

Menu **File › Duplicates and similar photos…**. The window stays open next to the main window.

For each photo, PhotoDeepView computes a **visual fingerprint**, locally and without AI: a summary of the picture that hardly changes when the photo is resized, recompressed or slightly edited, plus a measure of **sharpness**. The fingerprint is computed during indexing, in a few milliseconds per photo.

The window shows three kinds of groups:

- **Identical files**: the same file, byte for byte, in several places.
- **Similar photos**: the same picture in different files (a JPEG export of a RAW, a smaller version for the web, a light edit).
- **Bursts**: photos taken by the same camera less than 3 seconds apart, almost identical.

In each group, the **★ Suggested** photo comes first:

- for identical files, the one with the most complete record (edited by hand, then described);
- otherwise the sharpest; at almost equal sharpness (within 15 %), the heaviest, that is the best resolution.

It is only a suggestion. For each group:

- **Show in the list** shows the photos of the group in the main window, to compare them and open their record.
- **Remove the others from the index…** keeps the suggested photo and removes the others from the database, after confirmation. They are added to the exclusions (section 8), so they do not come back at the next indexing.

**Tight groups.** Each group only holds photos close to the group's reference photo, not just neighbours of neighbours. A burst covers at most 30 seconds.

**A window that stays light.** Only the groups visible on screen load their thumbnails, and at most 40 photos are shown per group. **Show in the list** shows them all in the main window.

**"Indexed several times" groups.** On Windows and macOS, the same file may have been indexed twice because its path was written with different capitals (for example `D:\Photos` and `d:\photos`). It is not a copy on disk: there is a single file, with two records in the index. For these groups, **Remove the others from the index…** does not add an exclusion, otherwise the file itself would be excluded. The **Clean up photos indexed several times…** button handles all these groups at once: the extra records go to the trash (they can be restored), without excluding the file, and the most complete record is kept. Since version 2.10.13, indexing no longer creates such duplicates.

To find photos that look alike without being the same picture (same place, same light, same mood), use [search by image](#3b-searching-by-image) instead.

**No file is ever deleted or moved.** To really delete a duplicate from the disk, do it yourself in the Finder, Explorer or Lightroom.

![Duplicates and similar photos](../images/en/doublons.png)

**Photos indexed before version 0.6.1.** The fingerprint was improved in 0.6.1 (it now tells apart skies, seas and gradients, which the old one confused): old fingerprints are erased by the update. These photos therefore have no fingerprint yet and are not compared: the window shows how many there are and offers **Compute missing fingerprints**. The computation runs in the background, without AI, with the usual banner (Pause, Stop). Indexing the folder again computes them too.

## 8b. People

Menu **File › People…**. Like the duplicates window, it stays open next to the main window.

**Everything happens on your computer.** Faces are found and compared by two small models shipped with PhotoDeepView. No picture is sent to a server, not even to your AI model (LM Studio, Ollama). Faces are searched during indexing, in about 0.1 to 0.3 seconds per face. Faces that are too small or too blurry are left aside.

![People](../images/en/personnes.png)

The window has three tabs:

- **Unnamed**: faces that look alike are grouped. Click **Name…** and type the person's name. If that name already exists, the faces are added to that person. **Ignore** sets aside an uninteresting group (passers-by, posters). Right-clicking a face lets you name it alone or ignore it, for example when a face has slipped into the wrong group.
- **To confirm**: unnamed faces that look like a person already named. Answer **Yes** or **No**. After a "No", that face is no longer suggested for that person. To answer several at once, tick faces (box under the face, or click the face; **Tick / untick all** ticks them all), then click **Yes for the N ticked** or **No for the N ticked**. As in the Finder or Explorer, clicking a face selects only that face, **Shift+click** selects all faces between the last one clicked and this one, and **Cmd+click** (Mac) or **Ctrl+click** (Windows) adds or removes one face. The **Faces shown** field sets how many faces are shown at once (20 to 1000, 60 by default): the more there are, the slower the display.
- **Named people**: each person with their faces. **Show photos** shows them in the main list. **Rename…** changes the name; a name already in use merges the two people. **Forget name…** makes their faces anonymous again. Right-clicking a face then **This is not this person** corrects a mistake.

![Faces to confirm](../images/en/personnes-a-confirmer.png)

**Lots of photos.** To build the groups, each unnamed face is compared with all the others. With tens of thousands of faces, the first opening can take one to several minutes. The computation uses all the processor cores, and the window shows its progress as a percentage. The groups are then kept in the database. On later openings, only the new faces (photos indexed since, faces of a forgotten person) are compared, and the display is fast. **Yes**, **No**, **Name…** and **Ignore** answer right away, without running the comparison again. A named or ignored face simply leaves its group. After naming many faces, **Recompute groups** runs the full comparison again, to split groups that only held together because of those faces.

**Name auto-completion.** When you name or rename, people already known are suggested from the first letter: the list narrows with each letter typed, the most often named people first, with their number of faces. The start of the name or of one of its words is enough ("el" suggests Élodie Martin and Marc Eliot), ignoring accents and capitals. Pick with the arrow keys then **Enter**, or click; **Enter** then confirms. Below the field, PhotoDeepView tells you whether the name joins an existing person or creates a new one, which avoids duplicates such as "Elodie" and "Élodie".

![Name auto-completion](../images/en/nommer-autocompletion.png)

**Nothing is ever named without you.** PhotoDeepView suggests, you decide. Names touch neither the files nor the Lightroom catalogs. They stay in the database, even if a photo is indexed again.

**Searching for a person.**

- Keyword search: type their name, or part of it ("elo" finds Élodie). Accents and capitals do not matter. You can add other words: "Élodie beach".
- Natural-language search: "Élodie on the beach" looks for "on the beach" among Élodie's photos only. "Photos of Élodie and Paul" shows the photos where they both appear.

A photo's record also shows the recognised people (**People** line).

**Photos indexed before version 0.5.** Their faces have not been searched yet. The window shows how many there are and offers **Find missing faces**, which runs in the background with the usual banner (Pause, Stop).

The option **Find faces during indexing (People)** is in **Settings › AI model** (section 10). It is ticked by default.

> The face models (SCRFD and ArcFace, from the InsightFace project) are published for non-commercial use. That suits a personal photo library.

## 8c. Exporting

Menu **File › Export**, or right-click in the photo list. Four formats:

- **PDF contact sheet…**: thumbnails in a grid on A4 pages, with the chosen attributes under each photo. The **title** is the first field of the export window. It is filled in with the name of the collection or the current search: simply type your own. You also choose the number of photos per row (2 to 6) and how **long texts** are shown (description, visible elements, chat answers): **the beginning** (4 lines, boxes of equal height) or **in full** (the default; boxes grow and the sheet continues on the following pages). Thumbnails are recomputed from the files, in the background (banner, Stop button). A photo that cannot be found keeps its box with "preview unavailable".
- **CSV table…**: one row per photo and one column per chosen attribute, in the chosen order. The file opens directly in Excel, Numbers or LibreOffice: the separator follows the computer's regional settings ("," in English, ";" in French) and accents are kept. Column titles follow the interface language.
- **HTML mini-site…**: a self-contained folder to open in any browser, even without Internet. See below.
- **Copy photos to a folder…**: copies the original files into the chosen folder, for example to send or edit them. Photos are **copied, never moved**. A file that already exists in the folder is **never replaced**: the copy gets another name, "(2)", "(3)"… The modification date is kept. Optionally, sidecar files with the same name follow the photo (Lightroom `.xmp`, Apple `.aae`).

### Choosing the attributes

For the contact sheet, the CSV and the mini-site, the export window shows the list of **attributes to include**. Tick the ones you want, then set their order with **Move up** and **Move down**. Your choice is remembered and used by all three formats.

| Group | Attributes |
|---|---|
| File | name, folder, full path, capture date, size |
| Shooting | camera, lens, aperture, shutter speed, ISO, focal length, GPS position |
| Lightroom | catalog, location of the photo in Lightroom, match level (same file, certain, probable) |
| AI | description, description translations (see [Translations](#8i-description-translations)), main subject, keywords, visible elements, people, AI model |
| AI chat | chat answers you saved, with the model and the date |
| Publication | caption, social media caption, alt text (the ones you saved, see [Publishing texts](#8g-publishing-texts)) |
| Other | rendering (colour, black and white…), image kind (photo, illustration…), star rating, collection, record edited by hand, prints and sales without price or buyer, sale prices and buyers (confidential) (see [Prints and sales](#8h-prints-and-sales)) |

The **Preset** menu ticks a common selection at once: **Standard** (name, date, people, description, keywords: the default), **Minimal** (name and date), **Complete** (everything except the full path and prints and sales) and **Lightroom** (name, date, catalog, location, match). As soon as you change the list, the preset becomes "Custom".

An attribute that is empty for a photo is **not shown**: a photo that is in no catalog has no empty Lightroom line. In the CSV, the column stays, with an empty cell. The description no longer prints the "Main subject" and "Keywords" lines: they are separate attributes. Keywords come from the AI description; failing that, from the file's IPTC keywords.

### The HTML mini-site

Choose a folder: PhotoDeepView creates a **new folder** in it named after the title ("Summer 2026", otherwise "Summer 2026 (2)"…: nothing is ever overwritten). Open the `index.html` file it contains:

- the home page shows the photos in a grid, with a **search box**: type a few words, and the photos that contain all of them stay shown (accents and capitals ignored);
- a click opens the **photo page**: the picture in large (1600 px) and all the chosen attributes, with Previous and Next. If you saved an **alt text** for the photo, it becomes the image's `alt` attribute (otherwise the file name), which helps screen readers;
- the site works **offline** and loads nothing from the Internet. It follows the system's light or dark mode.

The originals are not copied: only thumbnails and reduced images, in the `vignettes` and `images` subfolders. You can send the whole folder (as a ZIP for example) or copy it to a USB stick.

![HTML mini-site](../images/en/mini-site.png)

![Export options](../images/en/export.png)

Before each export, PhotoDeepView asks which photos to export: **the selected photos** (Shift or Cmd/Ctrl + click) or **the whole list shown** (the result of the current search or collection). Then you choose the destination file or folder.

**Export works during indexing or analysis.** It does not use the AI model: it appears in its own green banner, under the indexing one, with its progress bar and its **Stop** button, and it neither slows down nor interrupts indexing. One export at a time. Likewise, duplicates, people, collections, search and the record stay usable during indexing. Only the other background tasks (new description, detailed analysis, computing missing fingerprints or faces) wait for the current one to finish: a message says so in the status line.

### Printing

**File › Print…** (Cmd+P / Ctrl+P) prepares the PDF contact sheet of the selected photos or of the list shown, then opens it in the system PDF viewer. Choose the printer and print from that viewer. The window offers the same options as the contact sheet export (title, photos per row, attributes, long texts). The PDFs are kept for 7 days in the `impression` folder of the data folder, then deleted.

## 8d. Series and projects

A **series** (or project) gathers photos you choose, in the order you want: an exhibition, a book, a story, a selection for a competition. Menu **File › Series and projects…**. The window stays open next to the main window.

**My series.** The list of your series, with their number of photos and their note. **Show in the list** (or a double-click) shows the series in the main window, in its order. **Rename…**, a free **note** (exhibition venue, print size, deadline) and **Delete the series…**: only the series is deleted, its photos stay in the database and on the disk.

![Series and projects](../images/en/series.png)

**Adding photos.** Select them in the list (Cmd/Ctrl or Shift + click to take several), then right-click › **Add to a series…**: choose an existing series or name a new one. A photo can be in several series.

**When a series is shown**, the right-click menu also offers **Remove from the series** (the photo stays in the database), **Move earlier in the series** and **Move later in the series** to change the order. Exports (contact sheet, CSV, mini-site, copy) follow the order of the list: the simplest way to prepare the files of an exhibition.

**Suggesting a hanging order.** In the **My series** tab, **Suggest an order…** opens the window "Order of the series “name”" (it stays open next to the main window). Two ways to go about it:

- **Ask the AI** sends the model text only: the descriptions (without the keyword line), the keywords, the dates and the series note, **not the images**. A series cannot exceed 60 photos. The model proposes a curator's order: a strong opening, a thread, transitions that echo each other, a rhythm alternating wide and close shots, two near-identical images never side by side, an ending. It explains it in 3 to 6 sentences, shown under the thumbnails. The **Instructions** box (remembered) lets you guide it: start with…, end on…, alternate colour and black and white…
- **Visual transitions** is computed on your computer, without AI: starting from the photo currently first, each photo is followed by the most similar of the remaining ones (colours, light, composition; the same visual signature as search by image).

The proposed order is shown as numbered thumbnails. **It is applied only if you click "Apply this order"**; **Restore the previous order** then undoes it. Exports follow the series order. Your photos are never modified.

![Series order](../images/en/ordre-exposition.png)

**Suggested sessions.** The second tab groups the photos taken during the same outing: photos from the same day with no long gap between them (2 hours by default), at the same place if they have a GPS position (less than 3 km apart). The suggested name uses the date, the folder name if it means something, or the recognised people. Each suggestion shows the number of photos, the duration, the times, the place, the cameras and the people.

- **Create the series…** turns it into a series, after letting you change the name;
- **Show in the list** shows its photos so you can look at them first;
- **Ignore** removes it from the suggestions until the window is closed.

The gap between two sessions and the minimum number of photos are set at the top of the tab, then **Recompute**. The computation happens on the computer, without AI or connection. **Nothing is created without you**, and photos already in a series are no longer suggested.

![Suggested sessions](../images/en/seances.png)

## 8e. Hierarchical keywords

PhotoDeepView files all your photos' keywords in a **thesaurus**: a tree, for example *Places › Switzerland › Lavaux*. Menu **File › Keywords…**. The window stays open next to the main window.

**Where keywords come from.**

- the **Keywords** line of the AI descriptions (or of descriptions you edited by hand);
- keywords written in the files: IPTC, XMP, and the hierarchy saved by Lightroom (`lr:hierarchicalSubject`);
- on request, the photos' **Lightroom catalogs**: the **Read Lightroom keywords** button. Catalogs are only read, never changed; a catalog open in Lightroom is read from a copy.

A simple keyword that already exists in the tree joins it: if a photo is tagged *Places › Switzerland › Lavaux* and a description just says "Lavaux", it is the same keyword. The thesaurus updates itself after each indexing run and when you edit a description.

![Keywords](../images/en/mots-cles.png)

**The window.** Each keyword shows its number of photos, sub-keywords included; the number in brackets counts the photos tagged with the keyword itself. The box at the top filters the list.

- **Show photos** (or a double-click): the photos of the keyword and its sub-keywords;
- **Rename…**: all its photos follow; if the new name already exists at the same level, the two are merged;
- **Merge into…**: joins two keywords (for example "cat" and "cats");
- **File under…**: moves a keyword, with its sub-keywords, under another one (or to the top level, or under a keyword created on the spot);
- **New keyword…**: creates a keyword, filed under the selected one;
- **Discard…**: removes the keyword from all photos; its sub-keywords move up one level.

To add a keyword to photos, select them in the list, then right-click › **Add a keyword…**: pick one from the thesaurus or type a new name. Each photo's record shows its keywords with their full path.

**Your choices are remembered.** A description that uses an old name joins the renamed or merged keyword, and a discarded keyword does not come back with the next update. **Everything happens in the database**: your files, descriptions and Lightroom catalogs are not changed.

**Search.** Keyword search follows the hierarchy: searching for "Places" also finds photos tagged *Lavaux*. Exports (CSV, mini-site, contact sheet) use the thesaurus keywords.

## 8f. External drives and missing files

Your photos can be on an external drive or a network share (NAS). For a photographer, an inaccessible image is not necessarily a deleted image. PhotoDeepView therefore distinguishes **four states** for each photo's original:

| State | Meaning |
|---|---|
| **Available** | The original is in its place. |
| **Drive offline** | The external drive or network share is not connected. The photo stays in the database: you can search it, read its record and see its thumbnail. |
| **Moved** | The original has been found at another location; the new path remains to be confirmed. |
| **Missing** | The drive is there, but the original is no longer at its path and has not been found. |

In the list, a **Drive offline** or **Missing** badge marks these photos. The state recorded at the last check is also a criterion in the [advanced search](#advanced-search) (**File** choice).

**Empty or damaged files.** A 0-byte file, or one whose beginning contains only zeros (interrupted copy, damaged drive), no longer contains an image. Indexing reports it once ("Empty file" or "Damaged file") and then no longer reads it until its size and date change. PhotoDeepView never modifies it: if you have a copy, put it back in its place and it will be indexed normally.

**Viewing unplugged photos.** After each indexing run, PhotoDeepView keeps a 1600-pixel preview of the photos on external drives, in its data folder. The record and the full-screen viewer show it when the drive is unplugged, with a message saying so. This setting can be turned off in the **Check files** window.

**File › Check files…** reviews the whole database and records the state of each photo: available, drive offline (by drive), moved and missing. For each group:

- **Show in the list** shows the photos concerned;
- **Prepare for offline viewing** computes the previews of a connected drive's photos right away, before you unplug it. When the option is on, missing previews are prepared automatically after each task if there are few of them (200 at most); above that, PhotoDeepView asks first: **Prepare now**, **Later** (asked again at the next startup) or **Stop preparing** (unticks the option);
- **Search the photo folders** or **Search another folder…** finds missing photos, in three stages, from the fastest to the surest:
  1. **same name, same size, same date** taken (EXIF). If several files fit, their content decides;
  2. **same date and same image**: a renamed or re-saved file whose visual signature is almost identical. These files are marked "to check";
  3. **identical content**: same size and same SHA-256 fingerprint, whatever the name.

  The photos found become **Moved** and the list of files found is shown, with the stage that found them (it comes back the next time you open the window until you confirm). Each line has a checkbox: those found by image are **unticked** at first, check them before ticking them. **Relink to their new location…** updates the paths of the ticked photos, after confirmation; they become **Available** again. Records, descriptions, keywords, faces and series are kept;
- **Photo locations…** opens the folder mapping table ([below](#photo-locations)), faster when a whole folder or drive has changed path;
- **Move missing photos to the trash…** removes them from the list, after confirmation. Their records can be restored for 30 days ([The trash](#the-trash)).

![Check files](../images/en/verifier-fichiers.png)

**No file is moved, renamed or deleted**: only the paths stored in the database change, and only if you confirm.

### Photo locations

When a whole folder changes place (new drive, renamed NAS, photos moved from the Mac to the PC), there is no need to search for files one by one: **File › Backup and transfer › Photo locations…** (or the button of the same name in **Check files**) opens a **mapping table**.

![Photo locations](../images/en/emplacements.png)

- Each line pairs an **original folder** (as stored in the database, with its number of photos) with a **folder on this computer** (**Choose…** button). For example `/Volumes/Photos` → `D:\Photos`, or `\\NAS\Archives` → `/Volumes/Archives`. The `/` and `\` separators are adapted. PhotoDeepView suggests the folder when it recognises it (same folder name on a connected drive, or a mapping already used).
- **Preview** checks, **without changing anything**, what the change will give: for each line, the number of photos **found** and **not found** at the new location, the **conflicts** (the new path is already in the database for another photo) and the **Lightroom catalogs** found. The window also lists the photos that will stay missing for lack of a mapping, and in which folders.
- Folders on other computers of the network (`\\server\…`) are not checked unless you tick the box provided: Windows would send your session identity to those computers.
- **Apply** first makes a **copy of the database** next to it (`….avant-emplacements-YYYYMMDD-HHMMSS.bak`), then updates the paths of the photos and of the folders to index. Photos found become **Available** again; a path in conflict is left as it is. Records, descriptions, faces, series and keywords are kept, and no file is touched.

The mappings applied are remembered and suggested next time, here as when importing an archive.

## 8g. Publishing texts

For an exhibition, a website, a book or Instagram you need texts: a caption, a text for social media, an alt text for visually impaired people. PhotoDeepView has the local vision model (the same server as for descriptions) write them and leaves you to review them. Select one or more photos, then right-click › **Publishing texts…**. The window stays open next to the main window.

![Publishing texts](../images/en/textes-publication.png)

**The three texts.**

- **Caption**: one or two sentences for a website, a book or an exhibition label, with no hashtags;
- **Social media caption**: Instagram style, 2 to 4 sentences followed by 5 to 10 hashtags. A counter shows the length, up to 2,200 characters;
- **Alt text**: what the image shows, for visually impaired people (the alt attribute of a web page). 250 characters at most, with no hashtags and no "photo of".

The model sees the image, and also the photo's description, keywords, recognised people, date and place (IPTC city and country).

**The window's settings.**

- **Text language**: Français, English, Deutsch, Español, Italiano, Português or Nederlands. By default, the language of the descriptions; your choice is remembered;
- **Instructions**: a free box for the model (tone, exhibition to mention, hashtags to include…). It is remembered too.

**Writing and saving.**

- **Write with AI** writes the three texts of the photo shown; **Write for the N photos** applies to the whole selection, skipping photos whose texts are already drafted or edited. **Stop** interrupts the writing;
- you can correct each text by hand; **Copy**, next to each one, puts it on the clipboard;
- the **◀ ▶** arrows move from one photo to another;
- **Save** keeps the texts of the photo shown, **Save the N photos** those of the whole selection. **Nothing is saved before this click**, and **nothing is written into your photo files**: the texts are kept in the database, per language. Emptying a text and saving deletes it.

If the photo's file is offline or missing, the model cannot write: it needs the image.

**Exports.** Saved texts form the **Publication** attribute group (Caption, Social media caption, Alt text) of the CSV, the HTML mini-site and the PDF contact sheet, in the interface language when they exist in that language. The mini-site also uses them as the images' alt text.

**In the record.** Each photo's record also has a **Publishing texts** section, below the visible elements: the three texts saved in the chosen language, editable, each with a **Copy** button. **Write with AI** asks the model to suggest them for the photo shown; they are saved only with **Save record**. **More options…** opens the full window (language, instructions, several photos).

## 8h. Prints and sales

To keep track of your prints and sales (format, paper, number in a limited edition, price, buyer, gallery or exhibition), each photo's record has a **Prints and sales** section listing its lines, with a **Manage…** button. The window also opens by right-clicking a photo › **Prints and sales…**.

![Prints and sales of a photo](../images/en/tirages-ventes.png)

The window lists the photo's lines; the form lets you add or correct them:

- **Type**: Print or Sale; **Date** (format 2025-03-14); **Quantity**;
- **Format** (formats already used are suggested as you type) and **Paper or medium**;
- **Limited edition**: number / size, optional;
- **Total price** and **currency**; **Buyer**; **Place or occasion**; **Note**.

Buttons: **Add** (or **Save changes** for a selected line), **New line** (clears the form) and **Delete…**, which asks for confirmation.

**Warnings.** The record shows a ⚠ when an edition number is sold twice, when a number exceeds the edition size, or when the edition is sold out.

**Your data stays with you.** Everything is kept in the database, on your computer, client names included; nothing is sent anywhere and nothing is written into the photo files.

**The summary.** **File › Prints and sales…** opens the overview of the whole database:

![Prints and sales summary](../images/en/ventes.png)

- the **totals**: number of prints, sales, photos sold, revenue per currency, and the breakdown by year;
- a **Filter** box (file name, place, buyer, format…);
- **Show all printed or sold photos** displays those photos in the main window; **Show photo** shows the one of the selected line.

**Export.** The **Prints and sales** attribute (Other group) exports the lines **without price or buyer**. Prices and buyer names are only exported if you deliberately tick the **Sale prices and buyers (confidential)** attribute. The **Complete** preset ticks neither.

## 8i. Description translations

Descriptions are written in one language; you can keep translations of them (French, English, Deutsch, Español, Italiano, Português, Nederlands) without touching the original description, which never changes.

**In the record.** Below the description, the **Translation:** row lets you choose a language. **Translate with AI** sends **only the description text** (no image) to the configured vision server. The suggested translation is editable; it is saved only with **Save record**. An info line says which model translated it, whether it was edited by hand, and whether it is **outdated** (the original description has changed since: translate it again if needed).

**Translating the whole database.** **File › Translate descriptions…**:

![Translate descriptions](../images/en/traduire.png)

- choose the **language** and the scope: **Whole database** or **Photos shown in the list**;
- the **Also retranslate translations edited by hand** box is unticked by default: a hand-edited translation is marked and protected;
- the window shows how many descriptions will be translated; photos whose translation is up to date are skipped;
- translation runs in the background: **Pause** and **Stop** in the main window. Translations already done are saved.

**Search and export.** Search also finds words in translations. The **Description translations** attribute (AI group) is available in the PDF, CSV and HTML exports.

## 9. Index databases

All your photo libraries can fit in a single database. You can also create several, for example one per drive or per project. The **File** menu offers:

- **New database…** (Cmd/Ctrl + N): creates an empty database where you choose;
- **Open database…** (Cmd/Ctrl + O): opens an existing database;
- **Recent databases**: quickly reopens a recently used database.

The open database is shown in the status line and in the settings. PhotoDeepView refuses to open an SQLite file that is not one of its databases, so as never to damage it.

**Automatic backup copy.** When a new version of the software has to change the structure of a database, it first makes a copy next to it, for example `photodeepview.db.v5.bak`. An existing copy is never overwritten. If something went wrong, just open this copy (after renaming it to `.db`).

### Backing up and transferring the database

The **File › Backup and transfer** menu lets you keep a copy of the database, move it from a Mac to a PC (or the reverse) or give it to someone.

**Export a database archive…** saves a `.pdvarchive` file: a complete, consistent copy of the database (descriptions, edited records, analyses, chat, people, series, collections), plus a description of the folders where the photos are. The **photos themselves are not in the archive**: copy them separately (external drive, NAS…). An existing archive is never overwritten. Export works during indexing.

**Import an archive…** opens a window showing what the archive contains (number of photos, date, original system) and its **root folders**, for example `/Users/michel/Pictures`. For each one, tell PhotoDeepView where these photos are on this computer (**Choose…** button), for example `D:\Photos` on Windows. All paths are adapted, separators included (`/` on Mac, `\` on Windows); an empty field keeps the paths as they are. The **Preview** button shows, before the import, how many photos and Lightroom catalogs will be found with these folders, and which ones will stay missing (see [Photo locations](#photo-locations)). Then choose:

- **Replace the open database**: it is first **backed up** next to itself (`….avant-import-YYYYMMDD-HHMMSS.bak`), then replaced;
- **Create a new database**: you choose the file, which must not exist yet.

If the archive's root folders are on other computers of the network (Windows paths like `\\server\share\…`), the window shows a **Allow folders on other computers on the network** checkbox. Without it, these paths are never contacted (Windows would send your session identity to those computers) and the import is refused with a message; entering a local folder for that root folder works too. An archive whose database contains unknown rules or invalid photo fingerprints is refused without changing anything: only import archives you made yourself or received from someone you trust. Free disk space is checked before extraction.

The imported database then opens. The status line shows how many paths were adapted and how many files are not found at their new location: if so, check the folders you entered. Photos are never copied, moved or modified. An archive created by a newer version of PhotoDeepView is refused, without changing anything.

![Import an archive](../images/en/import-archive.png)

To go back after an import, open the `.bak` copy (File › Open database…, after renaming it to `.db`).

### Share an anonymized, encrypted archive

To hand your work to someone (an editor, a designer, another photographer, support) without giving away your private life, **File › Backup and transfer › Export a shareable archive…** prepares a suitable `.pdvarchive` archive.

![Shareable archive](../images/en/archive-partage.png)

- **Photos**: the whole database, the photos shown (the result of a search or of a [filter query](#filter-language)) or the selected photos. The other photos, and the people who appear in none of the shared photos, are not in the archive.
- **Anonymize** (ticked by default), on a **copy** of the database:
  - **people's names** become "Person 1", "Person 2"… everywhere: faces, descriptions, analyses, kept chat answers, publication texts, translations, keywords, series, saved queries;
  - **face vectors and images** are removed (the boxes and the pseudonyms stay);
  - **GPS coordinates** and **places** in the metadata (city, region, country) are removed;
  - the body and lens **serial numbers**, the camera **owner**, the **author**, the **copyright** and the contact details are removed from the metadata;
  - the **buyers**, places and notes of prints and sales are removed (formats, editions and prices stay);
  - the **paths**: root folders masked ("/PhotoDeepView/Folder 1/2024/IMG_0001.jpg", the default), or no original folder or file name at all ("photo-000123.jpg"), or kept as they are. Lightroom catalogs become "Catalog 1".

  Always removed from a shareable archive: the trash, the excluded folders, the addresses of your AI servers and the speed measurements. The copy is then **compacted**: the removed data does not stay hidden in the file.
- **Previews** (1024 px by default; 512 px, 1600 px or none): one image of each photo, re-encoded **without any metadata** (no GPS, no serial number). Whoever imports the archive sees the photos in the list, the record and the viewer, without the original files.
- **Encrypt with a password** (ticked by default): the archive is encrypted with **AES-256** (GCM mode, key derived from the password with PBKDF2-SHA-256, 600,000 iterations). At least 8 characters; an archive that was modified, truncated or opened with the wrong password is refused. **Without the password, the archive cannot be opened**, and there is no way to recover it. Send it by a different channel than the archive (phone, separate message).

The open database is **never modified**. Descriptions may still mention places ("in front of the Lausanne cathedral") or details spelled out in words: review them before sharing if it matters.

**Opening a shareable archive**: **Import an archive…** as usual. If it is encrypted, PhotoDeepView asks for the password. The import window shows whether the archive is anonymized and how many previews it contains. After the import, the previews are stored with the offline browsing previews: the photos are displayed even if their files are not on this computer. Like any archive you receive, it is checked before the import (unknown rules, invalid fingerprints, booby-trapped preview names, files that are not JPEGs: refused).

### Human work backup

**The principle.** PhotoDeepView can rebuild its database from the originals, but must never rely on the AI to preserve your work. Everything you did yourself is therefore backed up separately, in a readable file, and can be reapplied independently of a re-index:

![Human work backup](../images/en/travail-humain.png)

- **people's names** (and discarded faces);
- **records corrected** by hand (description, date, camera, place, colour rendering) and **corrected inventories**;
- the **chat answers** you kept;
- **series** (with their order and note), keywords **added by hand** and the **thesaurus organisation** (keywords created, renamed, merged or discarded);
- **prints and sales**, **publication texts** and **corrected translations**;
- **collections** and the list of **exclusions**.

AI descriptions are not in it: they can be redone.

**Automatic backup.** It is on by default: when a database is opened, every hour and when the application closes, PhotoDeepView writes the day's file `travail-humain-YYYY-MM-DD.json`, **only if something has changed**. The last 30 days are kept. The default folder is next to the database (`<database name>-travail-humain`). Choose another one, for example a folder synced with your cloud or a backup drive, in **File › Backup and transfer › Human work…**.

**Each photo is recognised by its content**, the SHA-256 fingerprint of its file, not by its path. The backup can therefore be reapplied to a database rebuilt from scratch, on another drive or on another computer (Mac or Windows). If the fingerprint has changed (retouched file), the photo is recognised by its path, then by its file name and size.

**Reapplying.** In the same window, **Reapply the selected backup…** (or **Reapply a file…**) first shows a **preview**, without writing anything: number of photos found (by fingerprint, by path, by name and size), photos not found (with their paths), records already corrected otherwise in the database (**conflicts**), people, series, collections and keywords. **Reapply** then completes the database:

- nothing is erased, and reapplying twice does not create duplicates;
- a record you have already corrected in the database is not replaced, unless you tick **In case of conflict, replace the database record with the one from the file**;
- if a photo's faces have not been searched yet, the names wait and are applied automatically when the faces are searched;
- a backup of the current human work is made just before.

**Export to a file…** saves the human work wherever you want, for example to send it to another computer.

### Database statistics

**File › Statistics…** summarises the open database, without changing anything:

- the key figures: number of photos, total file size, capture period, photos described by the AI, failures, records edited by hand, content analysed in detail, photos with a GPS position, photos in a Lightroom catalog, chat answers, faces and named people, excluded files;
- breakdowns as bars: by capture year, camera, folder, format, rendering (colour, black and white, toned) and AI model that wrote the descriptions. The longest lists keep the first 11 rows, and the rest is grouped under "Others".

![Statistics](../images/en/statistiques.png)

## 9a. Model performance

**File › Model performance…** compares how long each model takes to answer on each server. Measurements are taken during indexing (description) and detailed analysis, with nothing more to do.

**Measurements by model and server.** Choose the period: All measurements, Last 30 days, Last 7 days or Last 24 hours. The table gives, for each server, model and task (Description, Detailed analysis, Speed test):

- Answers and Failures;
- Average (s), Median (s), Fastest (s) and Slowest (s);
- Images/min: the speed of one server processing one photo at a time;
- Last measurement.

The fastest model for each task is shown in bold. Image preparation time is not counted.

**Speed test.** Tick the servers to compare: they describe the same photos, one after the other. Choose random photos (a number from 1 to 50, 5 by default) or "Use the N selected photo(s)", then click **Run test**. Only the durations are recorded: descriptions are never saved and records do not change. Avoid running an indexing at the same time: the measurements would be skewed.

**Clear measurements** resets the counters. The button asks for a second click: "Confirm clearing all measurements".

## 10. Settings

Open **File › Settings…** (Cmd/Ctrl + ,). The settings are spread over six tabs. Click **Save** to apply them.

![Settings](../images/en/parametres.png)

**AI model**
- **Server type**: Ollama, OpenAI-compatible (LM Studio, llama.cpp, vLLM…) or "Built into PhotoDeepView" (section 1a). With the built-in model there is no address and no key: the **Built-in models…** button opens the models window.

  ![Settings with the built-in model](../images/en/parametres-modele-integre.png)

- **Server address**, and **API key** if your server asks for one.
- **Model**: choose it from the list of models installed on the server (or on this computer for the built-in model). After changing the address, click **Refresh list**. A message says whether the connection worked.
- **Description language**: the language in which the model writes descriptions. At first start, it is the interface language. Descriptions already written are not translated: to redo them in the new language, use **AI analysis › Description…** (section 4). Natural-language search with bge-m3 understands both languages: a question in English also finds photos described in French.
- **Additional AI servers (parallel processing)**: if another computer on the local network runs Ollama or LM Studio, add it with **Add a server…**.
  - Enter its type, its address (for example `http://192.168.1.30:1234` for LM Studio, `:11434` for Ollama) and its API key if it asks for one.
  - Click **Test**: its model list fills in. Choose the same model as the main server, or an equivalent vision model.
  - During indexing, detailed analysis and new descriptions, photos are shared between all enabled servers, one at a time each. With two servers of the same power, processing goes about twice as fast. The banner shows the number of servers.
  - A server that fails does not block the others: they carry on, and take over the photo it was waiting to process once nothing else is left. Only an error specific to a photo (unreadable image, model too slow for it) counts it as a failure.
  - Search and chat always use the main server. Language, prompts and image size are the same for all.
  - Extra servers can be added alongside a built-in main model. The built-in model itself cannot be an extra server.
  - Untick **Enabled** to set a server aside without deleting it.
- **Size of the image sent to the model**: long side in pixels, 1536 by default, from 512 to 4096. It is used for the description, the chat, the detailed analysis and checking results by looking at the pictures. Larger gives the model more detail, but takes more time and memory. It can also be chosen next to the indexing button (**Image sent:**).
- **Cores used by the quick pass**: number of photos processed at the same time without AI, half of the cores by default, from 1 to the number of cores of the computer. The new number applies to the next indexing you start, not to the one in progress.
- **Analyse content in detail during indexing**: after the description, the model makes the inventory of visible elements of photos that do not have one yet (section 4a). Off by default, because indexing then takes about twice as long.
- **Find faces during indexing (People)**: ticked by default. Faces are found on your computer, without the AI model (section 8b).
- **Prevent the computer from sleeping during indexing and other tasks**: ticked by default. The display may turn off, but the computer stays awake until the task ends. On a Mac laptop, leave the lid open.
- **Maximum wait for an unreachable AI server (minutes)**: how long PhotoDeepView waits for a server that no longer responds (30 minutes by default); after that, indexing stops cleanly and the remaining photos will be processed next time.

**Prompts**

![Settings › Prompts (French interface)](../images/parametres-prompts.png)

- **Automatic description prompt**: the instruction sent to the model to describe each photo during indexing. Change it freely: style, length, points to describe…
  - Search needs the framing and the "Keywords:" line. If your text does not ask for them, PhotoDeepView adds them at the end.
  - The prompt actually sent is saved in each photo's record.
  - The new prompt applies to photos described afterwards. To apply it to photos already described, use **AI analysis › Description…** (section 4).
  - As long as you have not changed it, the default prompt follows the **description language**.
- **Detailed analysis prompt (visible elements)**: the instruction sent to the model to make the inventory of visible elements (section 4a). You can rewrite the context or the vocabulary.
  - PhotoDeepView always appends, after your text, the answer format (JSON with the fixed categories, at most 12 elements per category): your changes cannot prevent the answers from being read.
  - The full prompt sent is saved with each analysis.
  - To apply it to photos already analysed, select them then right-click › **AI analysis › Detailed content…**.
- **Chat prompt**: the model's role in the chat and the topics it accepts. The rule that flags off-topic questions (section 7) is always added, even if you change this text.
- **Restore the default prompt**: one click puts back the original text. Then click **Save**.

**Search**
- The server and the **embedding model** for natural-language search, with the **Refresh list** and **Test** buttons (see section 3).
- **Understand the request with the AI model**: on by default (see section 3).
- **Refine the ranking with the AI model**: more precise and slower option (see section 3).
- **Check the best results by looking at the pictures**: the most reliable and slowest option (see section 3).

**Interface**
- **Interface language**: **System language** (the default: French if your computer is in French, otherwise English), **Français** or **English**. The change applies the next time PhotoDeepView starts. Export labels (contact sheet, CSV, mini-site) follow this language too.
- **Show a thumbnail next to the file name**, and **thumbnail size**.
- **Data folder** and **open index database**, for information.

**Lightroom**
- **Catalog folder (.lrcat)**, optional.
- **Drive mappings** between Windows and Mac (see section 6).

**Exclusions**
- The list of files no longer indexed in the open database.
- **Remove from list**: the file will be indexed again at the next indexing.
- **Add files…**: excludes files without going through the main list.

*Indexing rules (since 2.11.0).* This tab also sets which files indexing skips on its own. The rules are on by default and you have the last word:
- **Ignored folders**: a list of folder names, one per line, case-insensitive. A folder with one of these names is ignored with all its content. Default list: node_modules, bower_components, .git, .svn, .hg, __pycache__, site-packages, .venv, venv, Program Files, Program Files (x86), ProgramData, Windows, AppData, $RECYCLE.BIN, System Volume Information, .Trash, .Trashes, .cache, Caches. The **Restore the default list** button brings it back.
- **Ignore software folders (containing an .exe, a .dll…) and .app bundles**: a folder containing .exe, .dll, .so, .dylib, .jar, .msi or .sys files is skipped with its subfolders, because its images are icons, buttons or interface backgrounds.
- **Ignore images smaller than … pixels**: the value applies to the longest side (300 by default, 0 for no limit). RAW files are never skipped for their size, and an image whose size is unknown is kept.
- The photo folder you choose is never ignored itself, only its subfolders. Folder watching follows the same rules. At the end of indexing, the status line says how many images were skipped as too small.
- **After saving, look for already indexed photos that these rules exclude (offered for the trash)**: after the settings are saved, PhotoDeepView counts them and asks before moving them to the PhotoDeepView trash. They leave the list and can be restored during the trash period; the files are never touched.

## 11. Supported formats

| Type | Extensions |
|---|---|
| Common images | JPEG, PNG, WebP |
| HEIC and TIFF | `.heic`, `.heif`, `.tif`, `.tiff` |
| RAW | `.dng`, `.cr2`, `.cr3`, `.nef`, `.arw`, `.raf`, `.orf`, `.rw2`, `.pef`, `.srw` |

For RAW files, PhotoDeepView uses the JPEG preview the camera saves in the file: it is fast and true to the camera's rendering. If there is none, the RAW is developed. Before being sent to the model, pictures are turned the right way up according to their EXIF orientation and reduced to the size chosen in the settings (1536 pixels on the long side by default). The thumbnail shown in the list is never sent to the model.

Each file is read only according to its extension (a `.jpg` is only read as a JPEG) and only the photo formats above are accepted: SVG, PostScript, PDF and other formats are not read, and pictures larger than 60,000 pixels per side or with more than 64 frames are refused.

## 12. Troubleshooting

See also the [FAQ](faq.md). File locations, `settings.json` settings, database contents and advanced troubleshooting: [technical documentation](technical-documentation.md).

**Quitting during a task.** You can close PhotoDeepView at any time, even during indexing or an export. The current task is stopped (the photo in progress will be redone next time), then the database is closed cleanly. Closing can take a few seconds: a small "Closing, please wait…" window stays visible until it is done.

- **"Connection failed" in the settings**: check that the AI server is started, that the address and port are right, and that no firewall blocks access from another computer.
- **"Natural-language search unavailable"**: the embedding model is not downloaded (in the server or in the built-in models), or the server does not answer. Open **Settings › Search** and click **Test**: the message says what is wrong. Keyword search works in the meantime. If the message mentions a model that is not loaded, see "Model not loaded in LM Studio" in the search section.
- **Message about memory with the built-in model**: close other applications (LM Studio, for example) or choose a lighter model (section 1a).
- **PhotoDeepView closed while the built-in model was working**: choose a lighter model, or try again with **Test** in **File › Built-in AI models…**.
- **No Lightroom link**: check the catalog folder, then run indexing again. For a catalog created on the other system, add a drive mapping.
- **Unexpected error**: it is written to the error log (see below).

### Error log

The **Help › Error log…** menu opens the `logs` folder inside the data folder:

- macOS: `~/Library/Application Support/PhotoDeepView/logs/`
- Windows: `%LOCALAPPDATA%\PhotoDeepView\logs\`

It holds one file per day, named `photodeepview-YYYY-MM-DD.log`, kept for 14 days. The screen shows a short cause; the file keeps the full detail (error type, inner errors, call stack, the photo and server concerned), as well as reconnections and retries. It contains the paths of your photos but no API key: you can attach it when reporting a problem.

A few short causes shown on screen:

- **Connection refused**: is LM Studio or Ollama running, with its server started?
- **Error 404**: check the model selected in Settings.
- **Error 401 or 403**: check the API key.
- **Server busy or overloaded**: PhotoDeepView retries, then moves on to the next photo.
- **Unreadable image**: the file is damaged or its format is not supported.
- **File not found**: the photo was moved, renamed or deleted, or its drive is unplugged.

### Checking for updates

PhotoDeepView **never** connects to the Internet on its own. It does so only when you ask: to index a website, to download a built-in model from Hugging Face or to check for updates. To find out whether a newer version exists, choose **Help › Check for updates…**. The software then reads the public list of versions on GitHub, once, without sending any information about you or your photos. It tells you whether you have the latest version, or offers to **open the new version's page** in your browser. Nothing is downloaded or installed automatically: you download the new version yourself, as the first time (see [Getting started](getting-started.md)). Your databases and settings are kept.

**About.** The **Help › About PhotoDeepView…** menu (and, on macOS, the application menu) shows the name of the software, its version, its author and its licence, with a link to [support my work](support.md). The software's icon, a white moth on ferns, is one of my photos: it is not under a free licence (© Micg, [all rights reserved](../../packaging/icon/LICENSE-ICON.md)).

![About](../images/en/a-propos.png)

---

PhotoDeepView, by Micg ([www.raga.photos](https://www.raga.photos)). Free software under the [MIT licence](../../LICENSE) (except the icon, © Micg, all rights reserved), provided "as is", without any warranty: you use it at your own risk. To support my work: [free contribution](support.md).
