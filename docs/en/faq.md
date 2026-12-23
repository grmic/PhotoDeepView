# Frequently asked questions

*Version 2.13.0. See also [Getting started](getting-started.md), the [user guide](user-guide.md) and [installation](installation.md). Version française : [FAQ](../faq.md).*

## Installation and language

**Do I need to install .NET or Git?**
No, with the ready-to-use version from the [Releases](https://github.com/grmic/PhotoDeepView/releases) page: download, open, that's it. See [Getting started](getting-started.md). .NET and Git are only needed to install from the source code.

**macOS or Windows shows a warning at first start.**
The published versions are not signed with a paid certificate. On a Mac, open **System Settings › Privacy & Security** and click **Open Anyway** at the bottom of the page. On Windows, click **More info** then **Run anyway**. Details in [Getting started](getting-started.md#on-mac-allowing-the-app-at-first-start).

**How do I switch the interface to French (or English)?**
**Settings › Interface › Interface language**, then restart PhotoDeepView. By default, it follows the computer's language. The description language is set separately, in **Settings › AI model**.

**Are descriptions already written translated when I change language?**
No. To redo them in the other language, select the photos, right-click › **AI analysis › Description…**. Natural-language search with bge-m3 understands both languages, so it is not needed for searching.

## Backup and files

**I deleted photos from the index by mistake.**
They are in **File › Trash…** for 30 days, with their whole record: **Restore** puts them back as they were ([guide](user-guide.md#the-trash)). The photo files themselves are never deleted.

**If I have to rebuild the database, do I lose my corrections and people's names?**
No. Your human work (names, corrections, series, keywords, prints, collections…) is backed up automatically every day it changes, in a JSON file linked to the photos by the fingerprint of their content. **File › Backup and transfer › Human work…** reapplies it to the new database, after a preview ([guide](user-guide.md#human-work-backup)).

**A photo is marked "Drive offline" or "Missing".**
"Drive offline": its drive is not connected, nothing is lost. "Missing": the drive is there but the file is no longer at its path; **File › Check files…** looks for it by name, size and content, and links it to its new location ([guide](user-guide.md#8f-external-drives-and-missing-files)).

## Privacy and safety

**Do my photos go to the Internet?**
No. With the built-in model, photos never leave the computer. With LM Studio or Ollama, pictures are only sent to that server, on your computer or your local network. Faces, duplicates and colours are analysed on the computer itself, without an AI model.

**Does PhotoDeepView connect to the Internet?**
Never on its own. Apart from your AI servers and the websites you index, it only connects when you ask: **Help › Check for updates…** (reads the public list of versions on GitHub) and downloading a built-in model from Hugging Face. No information about you or your photos is sent.

**How do I update PhotoDeepView?**
**Help › Check for updates…** tells you whether a newer version exists and opens its page. Download it and replace the old application: your databases and settings are kept.

**Can PhotoDeepView damage my photos or my Lightroom catalogs?**
No. It reads photos and catalogs without ever writing to them. It does not move, rename or delete any file. "Delete" and "Remove from index" only erase records from its own database. Export copies photos without ever replacing an existing file.

**What if I open a Lightroom catalog as a database by mistake?**
PhotoDeepView recognises its own databases and refuses to open any other SQLite file, before writing anything to it.

**Are my sales and my clients' names sent anywhere?**
No. Prints and sales (buyers, prices, places) stay in the database, on your computer. They are not written into the photos or anywhere else. When exporting, prices and buyers are only included if you deliberately tick the "Sale prices and buyers (confidential)" attribute.

**Does translation send my photos?**
No. Only the description text is given to the AI model you configured (built-in model, or a server on your computer or local network); no image is transmitted. Original descriptions never change.

**Are the names I give to faces shared?**
No. They stay in your database. They are written neither to the photos nor to Lightroom.

## AI models

**Do I still need LM Studio?**
No. PhotoDeepView can run a model itself: **File › Built-in AI models…** ([user guide](user-guide.md#1a-built-in-ai-models)). LM Studio, Ollama and network servers still work, if you prefer them.

**Which model should I choose?**
With the built-in model, follow the advice of the models window: Qwen3-VL 2B (the fastest, with more errors in details), 4B (a good balance) or 8B (the most accurate). With a server, a vision model with 7 to 8 billion parameters gives good descriptions: Qwen3-VL 8B (LM Studio) or Qwen2.5-VL 7B (Ollama). For natural-language search, take bge-m3 (in its GGUF version in LM Studio).

**Indexing with AI is slow: how can I speed it up?**
- Keep the **Quick pass, then AI** mode (next to "Describe with AI"): photos are searchable within minutes, and the AI then describes them afterwards.
- Choose a smaller image (**Image sent:** next to the indexing button, for example 1024 px instead of 1536 px). It is faster, with a little less detail.
- Add a second computer on the network as an additional server (Settings › AI model). Photos are then shared between the servers.
- Leave detailed content analysis off during indexing, because it doubles the time. You can run it later.
- Compare your models and servers in **File › Model performance…** to keep the fastest.
- Run the description at night with **File › Describe photos without description**.

**Does indexing stop when I search?**
It pauses during the search or the chat answer, then resumes on its own. Only the **Pause** and **Stop** buttons really stop it.

**Why didn't the detailed analysis name breasts or genitals?**
Before version 1.9.3, the default prompt did not clearly ask to name the visible parts of the body, and the model often left them out. Since 1.9.3, it explains the context (a photographer's private catalogue, artistic nudes of adults, use limited to searching) and asks to name breasts, nipples, buttocks, pubis and genitals precisely, and to state "fully nude" or "partly nude". Some models may still be reticent: a different vision model may help (Settings › AI model). The prompt can be adjusted in **Settings › Prompts**, block "Detailed analysis prompt (visible elements)". To redo the analysis of photos already analysed, select them, right-click, then **AI analysis › Detailed content…** (the whole-database command only handles photos not yet analysed).

**I changed my AI model: do I have to describe everything again?**
No. To redo just a few photos, right-click › **AI analysis**: you choose the model, and **Restore the previous version…** undoes it if you like the result less. **File › Compare descriptions between models…** has the new model write **proposals**, without replacing anything, then shows the old and the new description side by side, differences in colour. You take the new ones one by one or in a batch; records edited by hand are never replaced in a batch, and **Revert** undoes the last batch ([guide](user-guide.md#compare-descriptions-between-models)).

**The model described a photo badly.**
Correct the description in the record and click **Save record**. A record edited by hand is never replaced by the AI without your agreement, even if you run a description again.

**How do I compare the speed of my models or servers?**
**File › Model performance…** shows how long each model takes to answer on each server, measured during your indexings. For a fair comparison, run a **Speed test**: the ticked servers describe the same photos, and nothing is saved in the records. Do not index at the same time ([guide](user-guide.md#9a-model-performance)).

## Search

**What is the difference between keyword search and natural language?**
Keyword search finds the words typed, or part of them, in the file name, the path, the camera, the description, the visible elements and people's names. Natural language searches by meaning: "a woman dancing in a bright room" also finds "dancer in motion".

**Too many results, or not enough?**
In natural language, adjust the precision slider under the search field. The notches go from **Broad** to **AI-verified**.

**How do I find a person?**
First name them in **File › People…**. Then type their name, alone or with other words: "Élodie beach" or "Élodie on the beach".

**How do I find photos that look like another one?**
Right-click the photo › **Similar photos**, or **File › Search by image…**, or drag an image onto the list. Then choose what counts: overall, composition, light, colours and mood, or subject. The computation happens on the computer, without AI or connection ([user guide, section 3b](user-guide.md#3b-searching-by-image)).

**Search by image does not suggest some photos.**
They were indexed before version 1.4 and have no visual signature yet: click **Compute now** in the purple banner.

**How do I find photos of a given colour (blue, autumn tones)?**
**File › Search by colour…**: click a swatch in the palette, or type a #RRGGBB code. The photos where that colour dominates appear in the main window, with the share of the image it covers. The computation happens on the computer, without AI or connection ([user guide, section 3c](user-guide.md#3c-searching-by-colour)).

**Why doesn't colour search find my older photos?**
They were indexed before version 1.8 and do not have their dominant colours yet: open **File › Search by colour…** and click **Compute now**.

**How do I see how many photos I have per year, or browse my photos by date?**
**File › Timeline…**: a chart by year; click a bar to see the months, then the days, and double-click to show the period's photos in the main window ([user guide, section 3d](user-guide.md#3d-timeline)).

**How do I search by camera, lens, focal length or aperture?**
With the **Advanced search** button above the list, or directly in the search box: `85mm f/1.8`, `ISO 3200+`, `1/1000 s`, `portrait format`. These criteria are added to the classic search as well as to natural language ([guide](user-guide.md#advanced-search)).

**How do I make a precise search, for example "Marie, 4 stars, not at the wedding"?**
Start the search with `?`: `? person:Marie and rating>=4 not keyword:wedding`. This is the **filter language**: conditions on rating, people, camera, lens, dates, folders, file state…, combined with `and`, `or`, `not` and parentheses, and a sort (`sort:date-`). The **?** button in the box opens the help with examples, and a list suggests fields and values as you type ([guide](user-guide.md#filter-language)).

**Can I keep my queries?**
Yes: **★** button › **Save the query shown…**. A saved query can be run again, becomes a smart collection or an AI priority criterion, and is part of the human work backup. It is shown in the interface language.

**Can a filter query damage my database?**
No. It is fully checked before being run (only known fields and words are accepted), its values are never mixed into a command, and it runs read-only, with a time and size limit. There is no SQL mode.

**Can I have the 2026 photos, or a folder, described first?**
Yes: **AI priorities…**, next to the indexing button. Add criteria (year, folder, rating, Lightroom catalog, series, people, file type…), in the order you want, and choose whether to continue with the other photos afterwards or to stop ([guide](user-guide.md#ai-description-priorities)).

## Duplicates and people

**Does PhotoDeepView delete duplicates?**
No. It shows them and suggests the best photo of each group. "Remove the others from the index" only takes them out of the database. To delete a file, do it yourself in the Finder, Explorer or Lightroom.

**Some photos are not compared in the duplicates window.**
They were indexed before the visual fingerprint existed or was improved (version 0.6.1). Click **Compute missing fingerprints**.

**A face is in the wrong group.**
Right-click the face, then choose **Ignore this face** or **Name this face…**. If the face is already named, choose **This is not this person**.

**Can I use face recognition professionally?**
The face models (InsightFace) are published for non-commercial use. They suit a personal photo library. For commercial use, turn the option off in Settings › AI model.

## Databases and files

**How do I find a photo in the Finder or Explorer?**
Right-click the photo › **Show in folder**: the folder opens with the file selected. **Open file** opens it in your usual photo app.

**Where is my data?**
- On a Mac: `~/Library/Application Support/PhotoDeepView/`.
- On Windows: `%LOCALAPPDATA%\PhotoDeepView\`.

Databases created with **File › New database…** are where you saved them.

**How do I back up my database?**
**File › Backup and transfer › Export a database archive…**, even while the application runs ([user guide](user-guide.md#backing-up-and-transferring-the-database)). You can also quit PhotoDeepView, then copy the `.db` file. PhotoDeepView closes it cleanly when quitting, even during a task. Avoid leaving the database in a synced folder (kDrive, Dropbox, iCloud) while the application runs: syncing could copy a file being written.

**One database or several?**
A single database is enough for a whole photo library, even with several folders. Separate databases are useful to keep things apart, for example one per external drive or per project.

**I moved my photos.**
If a whole folder or drive has changed path, **File › Backup and transfer › Photo locations…**: give the new folder for each old one, check the **Preview** (photos and catalogs found, conflicts), then **Apply** ([guide](user-guide.md#photo-locations)). For isolated files, **File › Check files…**, then **Search another folder…**: the photos found (same name, size and date, same image, or same content) are relinked to their new path, with their records, descriptions, keywords and faces ([guide](user-guide.md#8f-external-drives-and-missing-files)). Remember to add the new folder to the photo folders too.

**My photos are on an external drive.**
When the drive is unplugged, its photos can still be viewed (record, thumbnail, preview) and are marked **Offline**. Previews are prepared after each indexing run; **File › Check files… › Prepare for offline viewing** computes them right away.

**How do I organise my keywords?**
**File › Keywords…**: rename, merge, file under another keyword, discard. Lightroom keywords, hierarchy included, can be imported. Only the database changes: not the files, not the catalogs.

**"This database comes from a newer version of PhotoDeepView".**
The database was updated by a newer version (on another computer, for example). It was neither opened nor modified: update PhotoDeepView (**Help › Check for updates…**).

**How do I hand over my database without revealing names, places or my folders?**
**File › Backup and transfer › Export a shareable archive…**: people's names become "Person 1"…, faces lose their vectors, GPS, places, serial numbers, author and buyers are removed, folders are masked. Previews without metadata let the recipient see the photos, and the archive is encrypted with AES-256 by a password to send separately. Your database is not modified ([guide](user-guide.md#share-an-anonymized-encrypted-archive)).

**I forgot the password of an encrypted archive.**
There is no way to open it without the password: that is the point of encryption. Make a new archive from the original database.

**Moving my database from Mac to PC (or the reverse)?**
On the first computer, **Export a database archive…**; copy the archive and the photos to the second one, then **Import an archive…** and tell PhotoDeepView where the photos are: paths are adapted to the other system. Do not use the same `.db` file on two computers at once. For Lightroom catalogs created on the other system, there are drive mappings (user guide, section 6).

**How do I prepare an exhibition or a book?**
Create a series (**File › Series and projects…**, or right-click › **Add to a series…**), put the photos in the order you want, then export it. The **Suggested sessions** tab groups the photos of one outing to get started faster. For the hanging order, **Suggest an order…** (My series tab) proposes one, either by the AI (from the texts only) or by visual transitions computed on your computer; nothing is applied before "Apply this order".

## Export

**How do I get a caption or alt text for Instagram or a website?**
Select the photos, then right-click › **Publishing texts…**. The local model writes a caption, a social media caption (with hashtags) and an alt text, in the language of your choice; review, correct, then **Save**. Nothing is written into your files. Saved texts can be exported (CSV, mini-site, contact sheet), and the mini-site uses them as the images' alt text.

**How do I choose the order of photos for an exhibition?**
Put them in a series, then **File › Series and projects…**, **My series** tab › **Suggest an order…**. Choose **Ask the AI** or **Visual transitions**, look at the proposed order, then **Apply this order** (or **Restore the previous order** to undo it).

**How do I print photos?**
**File › Print…** (Cmd+P / Ctrl+P) prepares a PDF contact sheet of the selected photos or of the list shown, then opens it in your system's PDF viewer: choose the printer there ([guide](user-guide.md#printing)).

**The contact sheet has the wrong title.**
The title is the first field of the export window. It is filled in with the current collection or search: simply type your own.

**The CSV table opens badly in Excel.**
The separator follows the computer's regional settings (comma in English, semicolon in French) and the file is UTF-8. If the CSV is opened on a computer set up differently, use **Data › From Text/CSV** in Excel and choose the right separator.

**How do I add the Lightroom location or chat answers to the export?**
Tick them in the **Attributes to include** list of the export window (or choose the **Lightroom** preset). The choice is remembered for later exports.

**Does the HTML mini-site send anything to the Internet?**
No. The pages only use the files of the folder created; a built-in security rule forbids the browser from loading anything from the Internet.

## Troubleshooting

**The application shows an unexpected error.**
The details are written to the error log: **Help › Error log…** opens the `logs` folder (one file per day, kept for 14 days). Attach that day's file to your report; it contains the paths of your photos but no API key.

**Natural-language search is unavailable.**
Open **Settings › Search** and click **Test**: the message says what is missing, for example a stopped server or a model that is not downloaded. Keyword search works in the meantime.

## Licence and support

**Is PhotoDeepView free?**
Yes. It is free software under the [MIT licence](../../LICENSE): you may use, copy and modify it freely. It is provided "as is", without any warranty: you use it at your own risk.

**How can I support the author?**
With a free contribution, of the amount you choose: see [Support my work](support.md).
