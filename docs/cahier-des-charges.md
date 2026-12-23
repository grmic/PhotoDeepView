# PhotoDeepView : cahier des charges

_Version 0.3, 12 décembre 2026. Document de travail._

## 1. Objectif

PhotoDeepView référence une photothèque personnelle. Pour chaque image d'un dossier, il enregistre dans une base de données :

- les métadonnées complètes du fichier ;
- une description du contenu rédigée par un modèle d'IA vision qui tourne hors ligne ;
- le ou les catalogues Lightroom qui référencent la photo, si l'utilisateur le demande.

L'utilisateur peut ensuite retrouver ses photos par une recherche en texte libre (« coucher de soleil sur la plage », « église romane »…).

## 2. Utilisateurs et plateformes

- Un utilisateur unique, sur son propre ordinateur. Pas de comptes, pas de serveur.
- **macOS** (Apple Silicon, poste de test : MacBook Pro M5 Pro) et **Windows 10/11 x64 et ARM64**, avec le même niveau de fonctionnalité.
- Interface en français. Les textes seront localisables plus tard.

## 3. Exigences fonctionnelles

### F1. Scan d'un dossier
- L'utilisateur choisit un dossier racine. Une case « Inclure les sous-dossiers », cochée par défaut et mémorisée, indique s'il faut aussi indexer les images des sous-dossiers.
- Formats reconnus : JPEG, PNG, WebP, HEIC/HEIF, TIFF et les RAW courants (DNG, CR2, CR3, NEF, ARW, RAF, ORF, RW2, PEF, SRW).
- Les fichiers cachés, les fichiers système et les dossiers inaccessibles sont ignorés sans bloquer le scan.

### F2. Métadonnées
- Extraction de **toutes** les balises disponibles : EXIF, IPTC, XMP, GPS, ICC, données propres aux fabricants.
- Les champs utiles à la recherche sont aussi rangés à part : date de prise de vue, appareil, latitude, longitude.
- Chaque photo reçoit une empreinte SHA-256. Une photo déplacée, renommée ou copiée est reconnue et n'est pas réanalysée.

### F2 bis. Couleur ou noir et blanc
- Chaque photo est classée automatiquement : **Couleur**, **Noir et blanc** ou **Monochrome viré** (sépia, cyanotype…).
- L'analyse porte sur les pixels de l'image, sans IA : elle est rapide et donne toujours le même résultat.
- Le résultat est affiché clairement dans la fiche, et un repère « N&B » ou « Viré » apparaît dans la liste. L'utilisateur peut le corriger.
- Les photos indexées avant l'arrivée de cette fonction sont analysées à la prochaine indexation.

### F3. Description par IA
- Le modèle est **local** (sur la même machine) ou sur un **ordinateur du réseau local**.
- Fournisseurs pris en charge, au choix de l'utilisateur :
  - **Ollama** (API native) ;
  - **toute API compatible OpenAI** : LM Studio, llama.cpp server, vLLM, LocalAI…
- Réglages : adresse du serveur, modèle (choisi dans une liste déroulante des modèles installés sur le serveur, avec un bouton pour l'actualiser), clé d'API facultative, langue des descriptions.
- La description est rédigée **en français par défaut**, ou dans la langue choisie. Elle se termine par une liste de mots-clés.
- Les images sont converties en JPEG et réduites avant l'envoi (1 536 pixels de côté long par défaut, réglable de 512 à 4 096 ; jamais la vignette) :
  - **RAW** : on utilise l'aperçu JPEG pleine taille que le boîtier enregistre dans le fichier. C'est rapide et fidèle au rendu de l'appareil. S'il n'y en a pas, le RAW est développé par Magick.NET (LibRaw).
  - **HEIC/HEIF et TIFF** : décodés par Magick.NET, de la même façon sur macOS et Windows.
  - L'orientation EXIF est appliquée, pour que le modèle voie l'image à l'endroit.
- Aucune image ne quitte le réseau local.

### F4. Lien avec Lightroom Classic (facultatif)
- L'utilisateur indique un ou plusieurs catalogues `.lrcat`, ou un dossier où les chercher.
- Pour chaque photo, le logiciel retrouve le ou les catalogues qui la référencent.
- Les catalogues sont ouverts **en lecture seule**. Si Lightroom est ouvert et verrouille le catalogue, on lit une copie temporaire.
- **Correspondance par le nom** : un catalogue peut ne référencer que les RAW alors que le fichier indexé est un JPEG exporté. Le logiciel cherche donc d'abord le même fichier (même chemin), puis le même nom de fichier sans l'extension, en ignorant la casse et les suffixes d'export courants (« -c », « -Modifier », « -Edit », « -2 »…). Comme des noms comme _DSF1082 se répètent d'un appareil ou d'une année à l'autre, la date de prise de vue (et l'appareil, s'il est connu) confirme le lien :
  - même fichier : **même fichier** ;
  - même nom et même date : **certain** ;
  - même nom, date inconnue d'un côté : **probable** ;
  - même nom mais date ou appareil différents : pas de lien.
  Le degré de certitude est affiché dans la fiche, avec le chemin vu par Lightroom.
- Les chemins sont comparés sans tenir compte de la casse, des séparateurs (`\` ou `/`) ni de la forme Unicode des accents. L'utilisateur peut déclarer des correspondances de disques (ex. `D:\Photos` ↔ `/Volumes/Photos`) pour un catalogue créé sur l'autre système.

### F5. Base de données et recherche
- Une base **SQLite** locale contient toutes les photothèques indexées.
- Depuis le menu Fichier, l'utilisateur peut **créer une nouvelle base** ou **ouvrir une base existante** (par exemple une base par disque ou par projet). Les bases récentes sont proposées dans le menu, et la dernière base ouverte est rouverte au démarrage.
- Le logiciel refuse d'ouvrir un fichier qui n'est pas une base PhotoDeepView (un catalogue Lightroom, par exemple), sans le modifier.
- Recherche plein texte dans les descriptions, les chemins et les réponses enregistrées depuis le chat, insensible aux accents.
- **Recherche en langage naturel** : l'utilisateur décrit la photo avec ses mots (« une femme aux cheveux roux, de dos ») et le logiciel propose les photos les plus ressemblantes, classées, avec un pourcentage de ressemblance. Recherche hybride : sens (embeddings d'un modèle local choisi par l'utilisateur dans la liste des modèles du serveur, par exemple bge-m3 ; même serveur que le modèle vision ou serveur distinct ; bouton « Tester » ; le modèle est intégré (2.12) ou servi par Ollama ou LM Studio) et mots-clés (FTS5, BM25), fusionnés par rang. Les embeddings sont calculés après chaque indexation et avant chaque recherche pour les fiches nouvelles ou modifiées. Sans modèle d'embeddings, la recherche se fait par mots-clés.
- **Analyse détaillée du contenu** : sur demande (sélection par clic droit › Analyse par l'IA, ou toute la base, en tâche de fond avec Pause et Arrêter) ou en option pendant l'indexation, le modèle vision dresse l'inventaire des éléments visibles par catégorie (personnes, corps, vêtements, animaux, objets, nature et ciel, lieu, véhicules, autres). L'inventaire est enregistré dans la base, affiché et modifiable dans la fiche ; une correction à la main n'est jamais remplacée sans confirmation. La recherche l'utilise avec un poids fort et des synonymes simples (seins/poitrine), sans que le décor passe devant le sujet.
- **Analyse par l'IA à la demande** (2.13) : par clic droit sur une ou plusieurs photos, description, contenu détaillé ou les deux, avec le modèle choisi (sans changer les Paramètres), pour ce qui manque ou pour tout. Ce qui est corrigé à la main n'est remplacé que sur demande. La version remplacée est gardée (5 au plus par photo) et peut être remise.
- Filtres à venir : date, appareil, lieu, catalogue Lightroom.

### F6. Chat avec le modèle
- Une fenêtre de chat permet d'envoyer des instructions libres au modèle au sujet d'une photo, par exemple : « J'aimerais que tu me donnes une critique artistique de l'image IMG3456.jpg ».
- La photo est celle sélectionnée dans la liste, ou celle dont le nom de fichier est cité dans le message. Si plusieurs photos portent ce nom, l'utilisateur choisit la bonne dans la liste.
- La conversation peut continuer sur plusieurs messages (le modèle garde le fil).
- Les questions sans rapport avec la photo ni avec la photographie (« Quelle est la capitale de la Suisse ? ») reçoivent une courte réponse marquée hors sujet, qui ne peut pas être enregistrée. Les questions légitimes (« Dans quel pays a été prise cette photo ? ») ne sont pas refusées.
- **Rien n'est écrit dans la base sans validation.** Après chaque réponse, l'utilisateur peut la corriger, lui donner un intitulé (« Critique artistique ») puis l'enregistrer, ou l'ignorer.
- Les réponses enregistrées apparaissent dans la fiche de la photo, avec le modèle utilisé, la date et le prompt, et sont trouvées par la recherche.
- De même, la fiche indique pour la description automatique le modèle, la date de rédaction et le prompt envoyé (base v6 : `description_prompt`, `described_utc`).

### F7. Modification des fiches
- Pour chaque photo indexée, l'utilisateur peut modifier : la description, la date de prise de vue, l'appareil, la latitude et la longitude.
- Il peut aussi modifier ou supprimer les réponses enregistrées depuis le chat.
- Une fiche modifiée à la main est marquée : une réindexation ne remplace jamais les changements de l'utilisateur.
- L'utilisateur peut **supprimer des entrées de l'index** : il sélectionne une ou plusieurs photos dans la liste (Cmd/Ctrl ou Maj + clic), puis touche Suppr ou clic droit. Deux actions, chacune avec confirmation :
  - **Supprimer** : la photo revient si son dossier est réindexé ;
  - **Supprimer et ne plus indexer** : le fichier est aussi ajouté à la liste des exclusions et ignoré par les indexations suivantes.
- Seule la base est modifiée : les fichiers photo ne sont jamais supprimés.
- La liste des exclusions (propre à chaque base) se consulte et se modifie dans **Paramètres › Exclusions** : retirer un fichier, ou en ajouter.
- Les métadonnées brutes (EXIF, IPTC, XMP) restent en lecture seule, car elles reflètent le contenu du fichier.
- Dans l'onglet Métadonnées, chaque colonne (groupe, balise, valeur) se trie d'un clic sur son en-tête (second clic : ordre inverse). Un champ filtre les lignes sur le texte (casse et accents ignorés, tous les mots doivent correspondre) et une liste restreint l'affichage à un groupe (EXIF, IPTC, XMP, GPS…).

### F8. Paramètres
- Un menu « Paramètres » ouvre une fenêtre qui regroupe les réglages, enregistrés d'une session à l'autre :
  - **Modèle d'IA** : type de serveur, adresse, clé d'API, modèle (liste déroulante), langue des descriptions.
  - **Interface** : langue de l'interface (français seulement pour l'instant), affichage et taille des vignettes.
  - **Lightroom** : dossier des catalogues, correspondances de disques entre Windows et Mac.
- Tous les textes de l'interface sont regroupés dans un fichier de ressources, pour que la traduction soit simple le moment venu.

### F8 bis. À propos
- Une entrée « À propos de PhotoDeepView… » affiche le nom du logiciel, sa version et l'auteur : Micg (www.raga.photos). Elle est dans le menu Aide sur toutes les plateformes, et aussi dans le menu de l'application sur macOS.

### F9. Vignettes
- Une petite vignette s'affiche à côté du nom de chaque fichier dans la liste. Elle peut être masquée dans les paramètres.
- Les vignettes sont gardées sur disque : elles ne sont calculées qu'une fois.

### F10. Traitement par lots
- Le traitement tourne en arrière-plan, avec son avancement affiché.
- **Pause / Reprendre** : la pause intervient après la photo en cours ; « Reprendre » continue au même endroit.
- **Consultation pendant l'indexation** : chaque photo apparaît dans la liste dès qu'elle est traitée. La recherche, les fiches et le chat restent utilisables pendant que l'indexation tourne, et la photo sélectionnée n'est pas remplacée.
- **Arrêter** : chaque photo est enregistrée dans la base dès qu'elle est terminée, donc rien de ce qui est déjà traité n'est perdu. Seule la photo en cours est refaite au prochain lancement.
- Un traitement interrompu reprend là où il s'est arrêté. Une photo inchangée et déjà décrite est sautée.
- Une erreur sur une photo (fichier corrompu, serveur IA indisponible) n'arrête pas le lot. Elle est comptée et visible.

### F11. Doublons et photos similaires (v0.4)
- Empreinte visuelle (hachage perceptuel) et netteté calculées en local, sans IA, pendant l'indexation.
- Groupes : fichiers identiques, même image dans plusieurs fichiers, rafales (même appareil, ≤ 3 s).
- Une photo suggérée par groupe (la plus nette, ou la fiche la plus complète pour des fichiers identiques) ; l'utilisateur décide.
- Jamais de suppression de fichier : on peut seulement retirer des photos de l'index, après confirmation.

### F12. Personnes (v0.5)
- Détection des visages et comparaison en local (aucun envoi d'image), pendant l'indexation (option cochée par défaut) ou en rattrapage.
- Groupes de visages qui se ressemblent ; l'utilisateur les nomme, confirme ou refuse les suggestions, ignore les visages sans intérêt.
- Recherche par nom (classique et langage naturel) ; noms affichés dans la fiche.
- Aucun nom n'est donné automatiquement ; fichiers et catalogues Lightroom jamais modifiés.

### F13. Export (v0.6)
- Planche-contact PDF (titre, 2 à 6 photos par ligne, description en option), tableau CSV, copie des fichiers dans un dossier.
- Export des photos sélectionnées ou de toute la liste affichée.
- Copie sans jamais remplacer ni déplacer un fichier ; fichiers annexes (.xmp, .aae) en option.
- (1.1) Attributs à inclure, communs au PDF, au CSV et au HTML : cochables, ordonnables, préréglages (Standard, Minimal, Complet, Lightroom), choix mémorisé ; un attribut vide n'est pas affiché. Groupes Fichier, Prise de vue, Lightroom (catalogue, emplacement, correspondance), IA, Chat IA (réponses enregistrées), Divers.
- (1.1) Mini-site HTML autonome hors ligne : grille avec recherche, une page par photo, images réduites, aucune ressource externe, jamais d'écrasement.

### F14. Langues, distribution et licence (v1.2)

- Interface en français et en anglais, selon la langue du système ou au choix ; langue des descriptions réglée à part ; exports dans la langue de l'interface.
- Clic droit sur une photo : afficher le fichier dans son dossier, ouvrir le fichier avec l'application par défaut.
- Versions prêtes à l'emploi sur GitHub Releases : exe Windows 11 et application Mac à puce Apple, vérifiées par un auto-test.
- Licence MIT avec exclusion de garantie ; contribution libre pour soutenir l'auteur (PayPal).

## 4. Exigences non fonctionnelles

- **Confidentialité** : aucune information sur l'utilisateur ni sur ses photos envoyée sur Internet. Pas de télémétrie.
- **Sécurité des données** : le logiciel ne modifie jamais les photos ni les catalogues Lightroom.
- **Performance** : le scan et l'extraction des métadonnées ne doivent pas attendre l'IA. Objectif : plus de 50 photos par seconde hors IA sur un disque SSD.
- **Robustesse** : bibliothèques de plus de 100 000 photos.
- **Maintenabilité** : code C# testé (tests unitaires sur le noyau), intégration continue sur macOS et Windows.

## 5. Hors périmètre de la version 1

- Lightroom « cloud » (Lightroom CC) : ses données ne sont pas dans un `.lrcat` local.
- Écriture des descriptions dans les fichiers XMP ou dans Lightroom.
- Reconnaissance des visages, recherche par similarité d'image ou « par le sens » (prévues plus tard).
- Version web ou mobile.

## 6. Questions ouvertes

Décisions prises le 12 décembre 2026 : application de bureau (Avalonia), une seule base pour tout, conversion RAW par l'aperçu intégré avec Magick.NET en secours.

1. **Correspondances de disques** Mac ↔ Windows : quels volumes et quels catalogues sont concernés ?
2. **Écriture XMP** : faut-il, plus tard, écrire les descriptions et mots-clés dans des fichiers XMP lisibles par Lightroom ?
3. **Modèle par défaut** : à choisir après essais sur le M5 Pro (candidats : Qwen2.5-VL, Qwen3-VL, Gemma 3).
4. **Distribution** : versions non signées publiées en 1.2 ; signature et notarisation Apple, certificat Windows : à décider (payants).
5. **Traduction** : français et anglais depuis la 1.2 ; d'autres langues, le moment venu ?
6. **Champs modifiables** : faut-il d'autres champs dans la fiche (titre, note, mots-clés séparés, personnes) ?
