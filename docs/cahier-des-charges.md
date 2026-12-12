# PhotoDeepView : cahier des charges

_Version 0.2, 12 décembre 2026. Document de travail._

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
- L'utilisateur choisit un dossier racine. Le logiciel parcourt aussi ses sous-dossiers.
- Formats reconnus : JPEG, PNG, WebP, HEIC/HEIF, TIFF et les RAW courants (DNG, CR2, CR3, NEF, ARW, RAF, ORF, RW2, PEF, SRW).
- Les fichiers cachés, les fichiers système et les dossiers inaccessibles sont ignorés sans bloquer le scan.

### F2. Métadonnées
- Extraction de **toutes** les balises disponibles : EXIF, IPTC, XMP, GPS, ICC, données propres aux fabricants.
- Les champs utiles à la recherche sont aussi rangés à part : date de prise de vue, appareil, latitude, longitude.
- Chaque photo reçoit une empreinte SHA-256. Une photo déplacée, renommée ou copiée est reconnue et n'est pas réanalysée.

### F3. Description par IA
- Le modèle est **local** (sur la même machine) ou sur un **ordinateur du réseau local**.
- Fournisseurs pris en charge, au choix de l'utilisateur :
  - **Ollama** (API native) ;
  - **toute API compatible OpenAI** : LM Studio, llama.cpp server, vLLM, LocalAI…
- Réglages : adresse du serveur, nom du modèle, clé d'API facultative, langue.
- La description est rédigée **en français par défaut**, ou dans la langue choisie. Elle se termine par une liste de mots-clés.
- Les images sont converties en JPEG et réduites (1 536 pixels de côté au plus) avant l'envoi :
  - **RAW** : on utilise l'aperçu JPEG pleine taille que le boîtier enregistre dans le fichier. C'est rapide et fidèle au rendu de l'appareil. S'il n'y en a pas, le RAW est développé par Magick.NET (LibRaw).
  - **HEIC/HEIF et TIFF** : décodés par Magick.NET, de la même façon sur macOS et Windows.
  - L'orientation EXIF est appliquée, pour que le modèle voie l'image à l'endroit.
- Aucune image ne quitte le réseau local.

### F4. Lien avec Lightroom Classic (facultatif)
- L'utilisateur indique un ou plusieurs catalogues `.lrcat`, ou un dossier où les chercher.
- Pour chaque photo, le logiciel retrouve le ou les catalogues qui la référencent.
- Les catalogues sont ouverts **en lecture seule**. Si Lightroom est ouvert et verrouille le catalogue, on lit une copie temporaire.
- Les chemins sont comparés sans tenir compte de la casse, des séparateurs (`\` ou `/`) ni de la forme Unicode des accents. L'utilisateur peut déclarer des correspondances de disques (ex. `D:\Photos` ↔ `/Volumes/Photos`) pour un catalogue créé sur l'autre système.

### F5. Base de données et recherche
- Tous les résultats sont stockés dans **une seule base SQLite** locale, pour toutes les photothèques.
- Recherche plein texte dans les descriptions, les chemins et les réponses enregistrées depuis le chat, insensible aux accents.
- Filtres à venir : date, appareil, lieu, catalogue Lightroom.

### F6. Chat avec le modèle
- Une fenêtre de chat permet d'envoyer des instructions libres au modèle au sujet d'une photo, par exemple : « J'aimerais que tu me donnes une critique artistique de l'image IMG3456.jpg ».
- La photo est celle sélectionnée dans la liste, ou celle dont le nom de fichier est cité dans le message. Si plusieurs photos portent ce nom, l'utilisateur choisit la bonne dans la liste.
- La conversation peut continuer sur plusieurs messages (le modèle garde le fil).
- **Rien n'est écrit dans la base sans validation.** Après chaque réponse, l'utilisateur peut la corriger, lui donner un intitulé (« Critique artistique ») puis l'enregistrer, ou l'ignorer.
- Les réponses enregistrées apparaissent dans la fiche de la photo et sont trouvées par la recherche.

### F7. Modification des fiches
- Pour chaque photo indexée, l'utilisateur peut modifier : la description, la date de prise de vue, l'appareil, la latitude et la longitude.
- Il peut aussi modifier ou supprimer les réponses enregistrées depuis le chat.
- Une fiche modifiée à la main est marquée : une réindexation ne remplace jamais les changements de l'utilisateur.
- Les métadonnées brutes (EXIF, IPTC, XMP) restent en lecture seule, car elles reflètent le contenu du fichier.

### F8. Traitement par lots
- Le traitement tourne en arrière-plan, avec une barre d'avancement et la possibilité de l'arrêter.
- Un traitement interrompu reprend là où il s'est arrêté. Une photo inchangée et déjà décrite est sautée.
- Une erreur sur une photo (fichier corrompu, serveur IA indisponible) n'arrête pas le lot. Elle est comptée et visible.

## 4. Exigences non fonctionnelles

- **Confidentialité** : aucune donnée envoyée sur Internet. Pas de télémétrie.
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
4. **Distribution** : signature et notarisation Apple, installeur Windows ?
5. **Champs modifiables** : faut-il d'autres champs dans la fiche (titre, note, mots-clés séparés, personnes) ?
