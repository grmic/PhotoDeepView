# Guide utilisateur de PhotoDeepView

*Version 2.13.0. Ce guide est mis à jour à chaque évolution du logiciel. Pour démarrer pas à pas, voir la [Mise en route](mise-en-route.md) ; pour installer depuis le code source, [Installer PhotoDeepView](installation.md) ; les réponses courtes sont dans la [FAQ](faq.md). English version: [User guide](en/user-guide.md).*

PhotoDeepView référence une photothèque personnelle. Il parcourt un dossier de photos, lit toutes leurs métadonnées, fait décrire chaque image par un modèle d'IA vision qui tourne sur votre ordinateur ou sur votre réseau, retrouve les catalogues Lightroom Classic qui contiennent chaque photo, et range le tout dans une base que l'on peut interroger en texte libre.

Rien ne quitte votre réseau : aucune photo n'est envoyée sur Internet. PhotoDeepView ne se connecte à Internet que si vous le demandez : pour indexer un site web (section 2 bis), télécharger un modèle d'IA intégré (section 1 bis) ou rechercher une mise à jour (section 12). Aucune information sur vous ni sur vos photos n'est envoyée.

**Vos fichiers ne sont jamais modifiés ni supprimés.** PhotoDeepView lit les photos et les catalogues Lightroom sans jamais y écrire. Il n'écrit que dans sa propre base.

**Votre travail est protégé indépendamment de l'IA.** PhotoDeepView peut reconstruire sa base à partir des originaux, mais ne dépend jamais de l'IA pour garder votre travail : les noms des personnes, les descriptions corrigées, les réponses du chat gardées, les séries, les mots-clés, les tirages et les collections sont sauvegardés automatiquement dans un fichier à part, et se réappliquent après une réindexation complète (section 9, [Sauvegarde du travail humain](#sauvegarde-du-travail-humain)).

![Fenêtre principale](images/fenetre-principale.png)

## Sommaire

1. [Avant de commencer](#1-avant-de-commencer)
   - [Les modèles d'IA intégrés](#1-bis-les-modèles-dia-intégrés)
2. [Indexer un dossier de photos](#2-indexer-un-dossier-de-photos)
   - [Passe rapide, puis l'IA](#passe-rapide-puis-lia)
   - [Priorités de la description par l'IA](#priorités-de-la-description-par-lia)
   - [Suivre l'indexation](#suivre-lindexation)
   - [Indexer un site web](#2-bis-indexer-un-site-web)
3. [Parcourir et rechercher](#3-parcourir-et-rechercher)
   - [Recherche avancée](#recherche-avancée)
   - [Langage de filtres](#langage-de-filtres)
   - [Filtrer par emplacement](#filtrer-par-emplacement)
   - [Visionneuse plein écran et diaporama](#3-bis-visionneuse-plein-écran-et-diaporama)
   - [Rechercher par image](#3-ter-rechercher-par-image)
   - [Rechercher par couleur](#3-quater-rechercher-par-couleur)
   - [Frise chronologique](#3-quinquies-frise-chronologique)
4. [La fiche d'une photo](#4-la-fiche-dune-photo)
   - [Analyse par l'IA (clic droit)](#analyse-par-lia-clic-droit)
   - [Comparer les descriptions entre modèles](#comparer-les-descriptions-entre-modèles)
   - [L'analyse détaillée du contenu](#4-bis-lanalyse-détaillée-du-contenu)
5. [Les métadonnées](#5-les-métadonnées)
6. [Le lien avec Lightroom](#6-le-lien-avec-lightroom)
7. [Discuter avec le modèle (Chat)](#7-discuter-avec-le-modèle-chat)
8. [Supprimer des photos de l'index](#8-supprimer-des-photos-de-lindex)
   - [La corbeille](#la-corbeille)
   - [Doublons et photos similaires](#8-bis-doublons-et-photos-similaires)
   - [Personnes](#8-ter-personnes)
   - [Exporter](#8-quater-exporter)
      - [Imprimer](#imprimer)
   - [Séries et projets](#8-quinquies-séries-et-projets)
   - [Mots-clés hiérarchiques](#8-sexies-mots-clés-hiérarchiques)
   - [Disques externes et fichiers introuvables](#8-septies-disques-externes-et-fichiers-introuvables)
      - [Emplacements des photos](#emplacements-des-photos)
   - [Textes de publication](#8-octies-textes-de-publication)
   - [Tirages et ventes](#8-nonies-tirages-et-ventes)
   - [Traductions des descriptions](#8-decies-traductions-des-descriptions)
9. [Les bases d'indexation](#9-les-bases-dindexation)
   - [Sauvegarder et transférer la base](#sauvegarder-et-transférer-la-base)
   - [Partager une archive anonymisée et chiffrée](#partager-une-archive-anonymisée-et-chiffrée)
   - [Sauvegarde du travail humain](#sauvegarde-du-travail-humain)
   - [Statistiques](#statistiques-de-la-base)
   - [Performances des modèles](#9-bis-performances-des-modèles)
10. [Paramètres](#10-paramètres)
11. [Formats pris en charge](#11-formats-pris-en-charge)
12. [En cas de problème](#12-en-cas-de-problème)
   - [Journal des erreurs](#journal-des-erreurs)
   - [Rechercher une mise à jour](#rechercher-une-mise-à-jour)

## 1. Avant de commencer

Le plus simple est de suivre la [Mise en route](mise-en-route.md) : téléchargement de la version prête à l'emploi pour Windows ou Mac, choix des modèles d'IA et premiers réglages. L'installation depuis le code source est décrite dans [Installer PhotoDeepView](installation.md).

Pour les descriptions, il faut un modèle d'IA vision. Trois solutions, au choix :

- **Le modèle intégré** (la plus simple) : PhotoDeepView fait tourner lui-même le modèle, sans autre logiciel. Voir la section [1 bis](#1-bis-les-modèles-dia-intégrés).
- **Ollama** : installez-le, puis téléchargez un modèle vision, par exemple `ollama pull qwen2.5vl:7b`. Il écoute sur le port 11434.
- **LM Studio** : chargez un modèle vision et démarrez le serveur local. Il écoute sur le port 1234.

Le serveur (Ollama ou LM Studio) peut tourner sur un autre ordinateur du réseau local. Indiquez alors son adresse dans les paramètres (par exemple `http://192.168.1.20:11434`).

Sans modèle d'IA, PhotoDeepView fonctionne quand même : décochez « Décrire avec l'IA ». Les métadonnées, les vignettes, la détection couleur / noir et blanc et le lien avec Lightroom sont alors enregistrés sans description.

## 1 bis. Les modèles d'IA intégrés

PhotoDeepView peut faire tourner lui-même un modèle d'IA. LM Studio et Ollama ne sont alors pas nécessaires. C'est un choix : les serveurs LM Studio, Ollama et ceux du réseau fonctionnent comme avant.

**Ouvrir la fenêtre.** Menu **Fichier › Modèles d'IA intégrés…**. On y accède aussi par **Paramètres › Modèle d'IA** : choisissez le **Type de serveur** « Intégré à PhotoDeepView », puis cliquez sur **Modèles intégrés…**. Au tout premier lancement d'une nouvelle installation, la fenêtre s'ouvre une fois d'elle-même. Rien n'est téléchargé sans un clic de votre part.

![Modèles d'IA intégrés](images/modeles-integres.png)

**Choisir un modèle.** La fenêtre examine l'ordinateur (mémoire, carte graphique) et indique le modèle conseillé. Chaque modèle a sa fiche : taille, mémoire nécessaire et licence.

| Modèle | À télécharger | Mémoire quand il travaille | À savoir |
|---|---|---|---|
| **Qwen3-VL 2B** | 1,6 Go | environ 2,9 Go | le plus rapide. Descriptions plus simples, avec plus d'erreurs de détail : dans nos essais, son analyse détaillée a pris un papillon de nuit pour une « mouche » |
| **Qwen3-VL 4B** | 3,0 Go | environ 4,7 Go | bon équilibre |
| **Qwen3-VL 8B** | 5,8 Go | environ 7,8 Go | le plus juste. Demande un Mac récent ou une bonne carte graphique |
| **bge-m3** | 0,6 Go | environ 0,9 Go | pour la recherche en langage naturel |

Les modèles Qwen3-VL sont sous licence Apache 2.0, bge-m3 sous licence MIT.

Le conseil suit ces repères :

| Votre ordinateur | Modèle conseillé |
|---|---|
| Mac à puce Apple avec 8 Go de mémoire | 2B |
| Mac à puce Apple avec 16 Go | 4B |
| Mac à puce Apple avec 24 Go ou plus | 8B |
| Carte graphique avec 4 Go de mémoire propre | 2B |
| Carte graphique avec 8 Go | 4B |
| Carte graphique avec 12 Go | 8B |
| Pas de carte graphique rapide | 2B |

**Télécharger.** Cliquez sur **Télécharger et utiliser**. Les fichiers viennent de Hugging Face (huggingface.co). Leur version est fixée et leur intégrité est vérifiée (SHA-256) avant l'emploi. L'espace libre sur le disque est contrôlé.

- **Arrêter** interrompt le téléchargement. **Reprendre le téléchargement** continue là où il s'était arrêté.
- Vous pouvez fermer la fenêtre : le téléchargement continue tant que PhotoDeepView est ouvert.
- Les modèles sont rangés dans le sous-dossier `modeles` du dossier des données. **Changer de dossier…** permet d'en choisir un autre.

**Utiliser.** **Utiliser ce modèle** choisit un modèle déjà installé. Si vous avez ouvert la fenêtre depuis les Paramètres, cliquez ensuite sur **Enregistrer**. La description des photos et la recherche sont indépendantes : la description peut utiliser le modèle intégré et la recherche rester sur LM Studio, ou l'inverse. Passer la description au modèle intégré ne change pas le serveur de la recherche. Changer de modèle de recherche oblige à préparer à nouveau toutes les fiches (section 3).

**Tester.** Le bouton **Tester** d'un modèle de description décrit une photo de la base, sans rien enregistrer. Il affiche le temps mis et une estimation pour 1000 photos.

**Supprimer.** **Supprimer** demande une confirmation, puis efface seulement les fichiers du modèle.

**Vitesse.** Le modèle utilise la puce graphique des Mac à puce Apple (Metal) et, sous Windows, une carte graphique compatible (Vulkan). Sinon, le processeur travaille seul, bien plus lentement. Sur une machine d'essai à 4 cœurs sans carte graphique, comptez environ 1 minute 30 par photo avec le 2B et près de 3 minutes avec le 4B. Sans carte graphique, réservez donc cette solution à une petite photothèque. La vitesse sur Mac et sous Windows avec une carte graphique n'a pas encore été mesurée : utilisez **Tester** pour connaître la vôtre.

**Mémoire.** Le modèle intégré traite une seule demande à la fois. Il est chargé à la première utilisation et libéré après 10 minutes sans utilisation. La mémoire libre est vérifiée avant le chargement. Si elle ne suffit pas, un message le dit : fermez par exemple LM Studio, ou prenez un modèle plus léger. Pendant une indexation, la tâche s'arrête alors et les photos restantes attendent la prochaine.

**Si PhotoDeepView se ferme tout seul.** Le modèle tourne dans PhotoDeepView : si le moteur plante, le logiciel se ferme. Au lancement suivant, il ne recharge pas ce modèle de lui-même. Choisissez un modèle plus léger, ou cliquez sur **Tester** pour réessayer. L'indexation reprend là où elle s'était arrêtée.

## 2. Indexer un dossier de photos

1. Cliquez sur **Ajouter un dossier…** et choisissez un ou plusieurs dossiers. Vous pouvez en ajouter autant que vous voulez, par exemple un dossier par disque ou par année. La liste est mémorisée.
2. Pour chaque dossier, laissez **Inclure les sous-dossiers** coché pour indexer aussi ses sous-dossiers (réglage par défaut), ou décochez-le pour ne traiter que ce dossier. Le bouton **✕** retire un dossier de la liste : ses photos déjà indexées restent dans la base. Un dossier introuvable (disque débranché) est signalé et ignoré par l'indexation. Une photo présente dans deux dossiers de la liste n'est traitée qu'une fois.
3. Cochez **Décrire avec l'IA** si vous voulez une description de chaque photo. Le modèle utilisé est rappelé à droite des boutons. Choisissez ensuite le mode à côté de la case (**Passe rapide, puis l'IA** par défaut) et, si besoin, la taille de **Image envoyée :** (1536 px par défaut). Voir « Passe rapide, puis l'IA » plus bas.
4. Cliquez sur **Lancer l'indexation**.

La ligne d'état indique la progression, le nombre de photos traitées et d'erreurs.

![Indexation en pause](images/indexation-pause.png)

**Le bandeau des tâches en cours.** Pendant une indexation, une analyse détaillée ou une nouvelle description, un bandeau bleu s'affiche en haut de la fenêtre. Il donne le nom de la tâche, une barre de progression, le nombre de photos traitées sur le total et la photo en cours. Il reste visible tant que la tâche tourne, avec ses boutons :

- **Pause** suspend le travail après la photo en cours. Le bandeau indique « en pause » et le bouton devient **Reprendre**.
- **Arrêter** termine la tâche après la photo en cours.

**Une tâche ne s'arrête que si vous le demandez.** Vous pouvez chercher, ouvrir des fiches, les modifier ou utiliser le chat pendant qu'elle tourne : elle continue.

**Pause automatique pendant une recherche ou le chat.** Dès que vous lancez une recherche en langage naturel ou posez une question au chat, la tâche en cours se met en attente après la photo en cours. Le bandeau indique « en attente : votre recherche ou le chat passe d'abord ». Le modèle d'IA répond ainsi d'abord à votre demande, et la tâche reprend toute seule dès qu'elle est terminée. Vous n'avez rien à faire. Si le modèle ne répond pas à temps ou si le serveur est injoignable, la tâche ne s'arrête pas : le bandeau l'indique, la photo est réessayée après une courte attente (10 secondes, puis jusqu'à 2 minutes), puis passée après trois essais, et la tâche continue avec la suivante.

**Serveur d'IA en panne.** (Ce paragraphe concerne les serveurs, pas le modèle intégré.) Si LM Studio ou Ollama ne répond plus pendant l'indexation (application fermée, ordinateur en veille, réseau coupé), les photos ne sont pas comptées en erreur. PhotoDeepView contrôle le serveur à intervalles croissants (5 s, 10 s, 20 s, 40 s, 1 min, puis toutes les 2 min) et reprend dès qu'il répond. Un bandeau orange indique le serveur, la cause, la durée et le prochain contrôle, par exemple « ⚠ Serveur d'IA 192.168.1.20:1234 injoignable depuis 3 min (Connexion refusée par le serveur d'IA : LM Studio ou Ollama est-il lancé, avec le serveur démarré ?). Nouveau contrôle dans 40 s, essai 5. », puis « ✓ Serveur d'IA 192.168.1.20:1234 : reconnecté. ».

- Un serveur occupé (erreurs 429, 500, 502, 503, 504) a droit à deux nouvelles tentatives.
- Un délai dépassé alors que le serveur répond reste une erreur pour cette photo seulement (le modèle est trop lent).
- Avec plusieurs serveurs, un serveur qui fonctionne reprend la photo d'un serveur en panne quand il n'y a plus rien d'autre à traiter. Au-delà de l'attente maximale (30 minutes par défaut, voir la section 10), le serveur en panne rend sa photo et s'arrête.
- Si tous les serveurs sont en panne, l'indexation s'arrête proprement avec un message. Les photos restantes seront traitées la prochaine fois : relancez simplement l'indexation.

**Pas de mise en veille pendant les tâches.** Par défaut, l'ordinateur ne se met pas en veille pendant l'indexation et les autres tâches (option dans **Paramètres › Modèle d'IA**). L'écran peut s'éteindre. Sur un Mac portable sur batterie, fermer l'écran met quand même en veille : laissez l'écran ouvert.

Dans les deux cas, tout ce qui est déjà traité reste enregistré. Une nouvelle indexation du même dossier reprend là où vous en étiez : les photos inchangées ne sont pas retraitées.

**Consulter pendant l'indexation.** Les photos apparaissent dans la liste au fur et à mesure. Vous pouvez les ouvrir, les rechercher et les modifier sans attendre la fin.

**Analyse détaillée pendant l'indexation (option).** Si **Paramètres › Modèle d'IA › Analyser le contenu en détail pendant l'indexation** est cochée, le modèle fait aussi l'inventaire des éléments visibles de chaque photo (voir la section 4 bis). L'indexation prend alors environ deux fois plus de temps.

**Surveiller les dossiers (option, désactivée par défaut).** Cochez **Surveiller ces dossiers et indexer automatiquement les nouvelles photos** sous la liste des dossiers. Tant que PhotoDeepView est ouvert, les photos ajoutées ou modifiées dans ces dossiers sont indexées toutes seules, une dizaine de secondes après la fin de la copie (par exemple après avoir vidé une carte mémoire). Le bandeau affiche « Surveillance : n photo(s) nouvelle(s) ou modifiée(s) ». Si une autre tâche tourne déjà, les nouvelles photos attendent qu'elle soit finie. Une photo supprimée ou renommée en dehors du logiciel n'est jamais retirée de la base. Pour les photos ajoutées pendant que le logiciel était fermé, lancez une indexation : seules les photos nouvelles ou modifiées sont traitées.

**Réindexer.** Une photo modifiée sur le disque est retraitée. Les corrections que vous avez faites à la main dans une fiche sont conservées.

### Passe rapide, puis l'IA

Décrire des milliers de photos avec l'IA prend du temps. Le choix à droite de **Décrire avec l'IA** (visible seulement quand la case est cochée) permet de travailler en deux temps :

- **Passe rapide, puis l'IA** (par défaut) : toutes les photos sont d'abord indexées sans IA (métadonnées, empreinte, couleurs, visages, lien Lightroom). Cela prend quelques minutes, même pour des milliers de photos. L'IA décrit ensuite les photos qui n'ont pas de description, sans refaire le travail de la première passe.
- **Passe rapide seulement (l'IA plus tard)** : seule la première passe est faite. Vous lancez l'IA quand vous voulez.
- **Une seule passe (photo par photo)** : chaque photo est traitée en entier, description comprise, avant la suivante. C'est le fonctionnement d'avant.

Le bandeau affiche d'abord « Passe rapide (sans IA) : … », puis « Description par l'IA : N photo(s) ».

**Consulter dès la fin de la passe rapide.** Les photos sont aussitôt cherchables par nom de fichier, date, appareil, lieu, mots-clés et personnes. La recherche en langage naturel et les descriptions arrivent avec la passe IA.

**Lancer l'IA plus tard.** Le menu **Fichier › Décrire les photos sans description** lance la passe IA sur toutes les photos de la base qui attendent leur description. Vous pouvez par exemple le faire la nuit. Les photos d'un disque débranché sont laissées pour plus tard.

**Arrêter et reprendre.** **Arrêter** conserve les descriptions déjà faites. En relançant, l'IA continue là où elle s'était arrêtée.

**Plusieurs photos à la fois.** La passe rapide (et toute indexation sans IA) traite plusieurs photos en même temps, une par cœur utilisé : par défaut la moitié des cœurs de l'ordinateur. Le bandeau l'indique (« — 6 photos à la fois »). Le nombre se règle dans **Paramètres › Modèle d'IA › Cœurs utilisés par la passe rapide** : plus de cœurs va plus vite, mais l'ordinateur reste moins disponible pour autre chose. La description par l'IA garde une photo à la fois par serveur : le modèle occupe déjà toute la puce graphique.

**Dossiers prioritaires.** Le bouton **↑** au début de chaque ligne de dossier monte ce dossier dans la liste. L'IA décrit les photos dans l'ordre de la liste, le premier dossier d'abord. Pour des priorités plus fines (une année, une note, un catalogue…), voir la section suivante.

**Taille de l'image envoyée.** Le choix **Image envoyée :** propose 768 px, 1024 px, 1280 px, 1536 px (par défaut) et 2048 px. Plus petit est plus rapide, plus grand donne plus de détails au modèle. Par exemple, 1024 px est nettement plus rapide que 1536 px. C'est le même réglage que dans **Paramètres › Modèle d'IA**, où l'on peut saisir n'importe quelle valeur de 512 à 4096.

### Priorités de la description par l'IA

Vous pouvez choisir quelles photos l'IA décrit en premier : d'abord les photos de 2026, puis celles d'un dossier, puis les photos notées 4 étoiles et plus, etc. Le bouton **Priorités de l'IA…**, à gauche de **Lancer l'indexation** (ou **Fichier › Priorités de la description par l'IA…**), ouvre la file de priorités.

![Priorités de la description par l'IA](images/priorites-ia.png)

![Modifier un critère de priorité](images/critere-priorite.png)

- **Ajouter un critère…** ouvre un formulaire. Une photo répond au critère si elle remplit **toutes** les conditions renseignées ; les conditions laissées vides sont ignorées. Conditions possibles :
  - **date de prise de vue** (« 2026 », « 2026-05 » ou « 2026-05-01 »), **appareil**, **objectif**, focale, ouverture, ISO, vitesse, orientation, format, visages : ce sont les critères de la [recherche avancée](#recherche-avancée) ;
  - **emplacements** : un ou plusieurs dossiers ; ou **seulement les photos des disques externes branchés en ce moment**, pour profiter d'un disque tant qu'il est là ;
  - **note minimale** (étoiles) et **étiquette de couleur**, lues dans les métadonnées XMP écrites par Lightroom, Bridge ou Capture One. Une note mise dans Lightroom n'est connue que si Lightroom l'a écrite dans le fichier ou son fichier .xmp ;
  - **catalogue Lightroom** : un catalogue précis, ou **dans un catalogue quelconque** (les photos que vous avez travaillées) ;
  - **série**, **collection** (sa recherche classique est refaite), **personnes** (avec visages, ou avec une personne nommée), **mot-clé** (sous-mots-clés compris) ;
  - **types de fichiers** (RAW, JPEG, HEIC, autres) et **indexées depuis N jours** ;
  - une **requête de filtres** (`personne:Marie et note>=4`, sans le `?`) pour tout ce que le formulaire ne prévoit pas : voir [Langage de filtres](#langage-de-filtres). Une requête enregistrée avec ★ devient aussi un critère par **Ajouter aux priorités de l'IA** ;
  - l'**ordre à l'intérieur du critère** : ordre habituel, prises de vue les plus récentes ou les plus anciennes d'abord, ou dernières photos ajoutées d'abord.
- Les critères s'appliquent **dans l'ordre de la liste** : flèches **↑** et **↓** pour les déplacer, **Modifier…** (ou double-clic) et **Retirer**. Une photo ne compte qu'une fois, dans le premier critère auquel elle répond. Sous chaque critère, le nombre de photos sans description qui y répondent.
- **Ensuite** : **Puis continuer normalement avec les autres photos**, ou **Puis s'arrêter** (les autres photos attendent ; relancez plus tard ou changez de choix). Avec **continuer**, le bandeau compte toutes les photos à décrire et précise combien passent en premier, par exemple « Description par l'IA : 1528 photo(s) prioritaire(s), puis 93508 autre(s) ». Pour ne décrire que les photos des critères, choisissez **Puis s'arrêter**.
- **Préréglages** : donnez un nom à la file et **Enregistrez-la** ; **Charger** la remet en place plus tard.
- La case **Appliquer ces priorités** active ou suspend la file sans l'effacer. Le bouton de la fenêtre principale affiche « Priorités de l'IA : N critère(s) » tant qu'elle est active.

La file s'applique après la passe rapide d'une indexation et à **Fichier › Décrire les photos sans description**. Les dossiers de la liste départagent les photos à l'intérieur d'un critère et pour les autres photos.

**Décrire en priorité.** Clic droit sur des photos de la liste, puis **Analyse par l'IA › Décrire en priorité les photos sans description** : ces photos sont décrites tout de suite, puis la file de priorités continue. **Fichier › Décrire d'abord les photos affichées** fait de même avec tous les résultats d'une recherche. Les photos déjà décrites sont laissées telles quelles (pour les refaire, utilisez [Analyse par l'IA › Description…](#analyse-par-lia-clic-droit)).

### Suivre l'indexation

Pendant l'indexation, le bandeau bleu donne la vitesse à côté du compteur, par exemple « 12 images/min (5 dernières min) · 10 depuis le début ». Seules les photos décrites par le modèle comptent (ou indexées, sans IA) : les photos déjà décrites, simplement sautées, ne comptent pas, et le temps de pause non plus.

- **Une ligne par serveur d'IA** : son adresse, son adresse IP entre parenthèses, le chemin complet de la photo en cours et sa vitesse, par exemple « 192.168.1.20:1234 (192.168.1.20)  /chemin/complet/photo.jpg  6 images/min · 42 photo(s) ». Sans IA, la ligne s'appelle « cet ordinateur (sans IA) ».
- **Les erreurs** n'apparaissent que s'il y en a, avec leur nombre et la dernière.
- **Replier le bandeau** avec le bouton **▾** (puis **▸** pour le rouvrir) : il tient alors sur une ligne avec le titre, le compteur et la vitesse. La zone **Dossiers de photos** se replie de la même façon et montre « N dossier(s) : noms ». Ces deux choix sont gardés d'une fois à l'autre.
- **Figer la vue** : cette case, au-dessus de la liste, empêche la liste ou la grille de changer pendant l'indexation. Un bouton « N nouvelle(s) image(s) : afficher » les ajoute quand vous le décidez. Décocher la case fait de même. Sans figer la vue, la liste suit l'indexation : quand plus de 50 nouvelles photos arrivent d'un coup, elle est refaite en une fois, au plus toutes les 10 secondes, au lieu de les insérer une à une. La photo sélectionnée reste sélectionnée, et une modification en cours dans sa fiche n'est pas perdue.

## 2 bis. Indexer un site web

PhotoDeepView peut aussi indexer les images d'un site web, en général le vôtre (portfolio, boutique, blog). Vous voyez ainsi **quelles photos de votre bibliothèque sont publiées, et où**.

1. Menu **Fichier › Sites web…**.
2. Tapez l'adresse du site, par exemple `https://www.mon-site.ch`, et le nombre de pages à lire au plus (200 par défaut, jusqu'à 5000).
3. Cliquez sur **Indexer le site**. L'avancement s'affiche dans le bandeau de la fenêtre principale, avec **Pause** et **Arrêter**.

![Sites web](images/sites-web.png)

**Comment le site est lu.** PhotoDeepView lit les pages comme un visiteur, sans exécuter de JavaScript : il commence par la page donnée, lit le plan du site (sitemap) s'il en a un, puis suit les liens vers les autres pages du **même site**, jusqu'au nombre de pages choisi. Il respecte le fichier `robots.txt` du site (pages interdites, délai entre deux requêtes) et fait une pause d'une demi-seconde au moins entre deux requêtes, pour ne pas surcharger le serveur. Il se présente comme « PhotoDeepView ». Les images trouvées dans les pages sont retenues : balises d'image (dont la version la plus grande proposée par le site et les images chargées au défilement), liens vers une image en grand, image de partage et fonds d'écran des blocs. Quand le site publie la même image en plusieurs tailles, seule la plus grande est gardée.

**Les images.** Seules les vraies photos JPEG, PNG et WebP d'au moins 400 pixels de côté sont gardées : icônes, logos et boutons sont ignorés. Le format est vérifié d'après le contenu du fichier, pas d'après son nom. Les images sont copiées dans un cache à côté de la base (dossier `nom-de-la-base-web`), puis indexées comme vos photos : description par l'IA, analyse détaillée si elle est activée, empreinte visuelle, couleurs, visages. La fiche d'une image du web indique son adresse, la ou les pages où elle paraît et son texte alternatif.

**L'original dans votre bibliothèque.** Après l'indexation, PhotoDeepView cherche l'original de chaque image parmi vos photos, avec la recherche par image. Il compare les images elles-mêmes, jamais les noms de fichiers : `DSF1234.RAF` est retrouvé même si le site l'a publié sous `papillon-blanc-expo.jpg`. Trois cas :

- **même fichier** : contenu identique ;
- **même image** : autre taille, compression ou noir et blanc, le cas le plus courant pour un export web ;
- **lien probable avec l'original**, avec un pourcentage : recadrage, retouche ou image retournée. La fiche indique « Lien probable avec l'original : DSF1234.RAF (78 %). À vérifier… ».

Le pourcentage combine l'empreinte de l'image, la comparaison des couleurs, de la lumière et de la composition, et, si la recherche en langage naturel est configurée, le sujet de l'image. Pour chaque image du web, PhotoDeepView garde aussi jusqu'à cinq **originaux possibles** : le bouton **Originaux possibles (N)** de la fiche les montre dans la liste, avec leur pourcentage.

**Vérification par l'IA locale.** Si la case **Faire vérifier les liens probables par l'IA locale** est cochée dans la fenêtre Sites web (cochée par défaut), PhotoDeepView envoie à votre modèle de vision l'image du web et l'original possible côte à côte, et lui demande s'il s'agit de la même prise de vue. S'il confirme, la fiche indique « confirmé par l'IA » avec sa confiance ; s'il refuse, l'original proposé est retiré et le candidat suivant est essayé (trois au plus). Rien ne quitte votre ordinateur ou votre réseau local. La recherche par image a besoin des signatures visuelles de vos photos : si certaines manquent, la fenêtre Sites web le signale avec un bouton **Calculer maintenant**.

Les sites suppriment souvent les métadonnées des images. Quand l'original est trouvé, la date de prise de vue, l'appareil et le lieu de l'original complètent la fiche de l'image du web (seulement les champs vides). La fiche de l'original indique à son tour **Publiée sur le web**, avec les pages et un bouton **Ouvrir** pour chaque adresse, et **Afficher les images du web**.

Dans la fiche d'une image du web :

- **Afficher l'original** montre la photo de la bibliothèque ;
- **Ce n'est pas l'original** retire la proposition ; PhotoDeepView ne cherchera plus d'original pour cette image ;
- **Chercher l'original à nouveau** relance la recherche automatique, puis la vérification par l'IA si elle est activée (l'IA juge à nouveau les photos ressemblantes). Une barre animée et une phrase sous le résumé montrent l'avancement, puis le résultat : original retrouvé, confirmé par l'IA, lien probable avec son pourcentage, ou aucune photo ressemblante. Si des photos n'ont pas encore de signature visuelle, la phrase le signale ;
- **Originaux possibles (N)** montre les photos ressemblantes, avec leur pourcentage et l'avis de l'IA.

![Image d'un site web dans la liste](images/fiche-image-web.png)

Pour choisir l'original vous-même, sélectionnez l'image du web et sa photo dans la liste (Cmd/Ctrl + clic), puis clic droit › **Lier l'image du web à son original**.

**La fenêtre Sites web** liste les sites indexés, avec leur nombre d'images, de pages lues et la date de mise à jour. Pour chaque site :

- **Mettre à jour** relit le site. Les images déjà dans le cache ne sont pas retéléchargées. Si toutes les pages ont pu être lues, les images qui ne sont plus sur le site sont retirées de la base et du cache ;
- **Afficher les images** et **Sans original** montrent ses images dans la liste ;
- **Rechercher les originaux** compare à nouveau ses images à toute la bibliothèque, par exemple après avoir indexé d'autres photos ;
- **Retirer** (deux clics pour confirmer) retire le site, ses images et son cache. Vos photos ne sont pas touchées.

Le bouton **Afficher mes photos publiées sur le web** montre toutes les photos de votre bibliothèque dont une copie a été trouvée sur un site.

**Limites.** Un site dont les images sont affichées uniquement par JavaScript (certaines galeries) peut sembler vide : PhotoDeepView ne lit que ce que la page contient. Une page protégée par un mot de passe n'est pas lue. Si `robots.txt` ne répond pas (erreur du serveur), le site n'est pas lu du tout, comme le veut la règle. Pour votre sécurité, une page d'un site ne peut pas faire contacter un appareil de votre réseau local (box, NAS, imprimante) : seul le site que vous avez donné peut être sur le réseau local. N'indexez que vos propres sites, ou des sites dont vous avez l'accord.

## 3. Parcourir et rechercher

La liste de gauche montre chaque photo avec sa vignette, son nom et sa description complète. Une étiquette signale les photos en noir et blanc (**N&B**) ou virées (**Viré**, par exemple sépia).

**Liste ou grille.** Les boutons **☰ Liste** et **▦ Grille**, au-dessus des photos, changent l'affichage. En grille, seules les vignettes apparaissent, avec le nom du fichier et les étiquettes (N&B, pertinence de la recherche). Pour lire la description, laissez la souris sur une vignette ou ouvrez la fiche. Le curseur à côté des boutons règle la taille des vignettes, de 80 à 480 pixels. Au-delà de la taille ordinaire, PhotoDeepView calcule des vignettes plus fines, une seule fois par photo. La sélection multiple (Maj ou Cmd/Ctrl + clic), le clic droit et les flèches du clavier marchent comme dans la liste. Même avec des milliers de photos, seules les vignettes visibles sont chargées à l'écran. Une vignette encore jamais affichée est calculée depuis la photo d'origine, ce qui peut prendre un instant sur un disque externe ou un partage réseau : les photos à l'écran passent toujours en premier, et celles que vous avez seulement fait défiler ne sont pas calculées. Le mode et la taille choisis sont gardés pour la prochaine ouverture.

**Ordre.** La liste et la grille contiennent toute la base, sans limite. Les fiches ne sont lues que pour les lignes affichées, par paquets de 200, et l'état des fichiers (« Hors ligne », « Introuvable ») n'est vérifié qu'à l'affichage. La liste déroulante à côté de **Figer la vue** choisit l'ordre : **Date de prise de vue** (par défaut, les plus récentes d'abord ; la date du fichier sert si la photo n'a pas de date de prise de vue), **Dossier** (ordre alphabétique du chemin complet) ou **Date d'indexation** (l'ancien ordre). Le choix est gardé. La recherche en langage naturel garde son classement par pertinence. En vue liste, une ligne sous le nom de chaque photo rappelle l'information du tri choisi : « Prise de vue : … » (ou « Sans date de prise de vue · fichier : … »), « Dossier : … » ou « Indexée le … ». Pour les photos indexées avant la version 2.11.1, la date d'indexation est celle de la dernière mise à jour de leur fiche.

![Liste en grille](images/grille.png)

**Clic droit sur une photo.** En liste comme en grille, un clic droit sur une photo propose en premier :

- **Afficher dans le dossier** : ouvre le Finder (Mac) ou l'Explorateur (Windows) avec la photo sélectionnée dans son dossier. Si le fichier a disparu mais que son dossier existe, le dossier s'ouvre.
- **Ouvrir le fichier** : ouvre la photo avec l'application par défaut de votre ordinateur (Aperçu, Photos, Lightroom…). Avec plusieurs photos sélectionnées, les dix premières s'ouvrent. Seuls les fichiers photo reconnus sont ouverts, jamais un programme.

Viennent ensuite le sous-menu [Analyse par l'IA](#analyse-par-lia-clic-droit), l'export et la suppression de l'index, décrits plus bas.

Tapez votre recherche dans le champ en haut de la liste, puis appuyez sur Entrée ou cliquez sur **Rechercher**. La recherche porte sur les descriptions et les réponses enregistrées depuis le chat. Elle ignore les accents : « foret » trouve « forêt ».

### Recherche en langage naturel

Vous ne vous souvenez plus du nom du fichier ni de la date ? Décrivez simplement la photo avec vos mots, par exemple : « C'est une femme avec des cheveux roux, elle est de dos ». PhotoDeepView propose alors les photos qui ressemblent le plus à votre description, de la plus proche à la moins proche. Une étiquette bleue indique la **pertinence** de chaque photo par rapport à la meilleure : 100 % pour la première, puis des valeurs décroissantes, dans l'ordre de la liste.

![Recherche en langage naturel](images/recherche-langage-naturel.png)

- L'interrupteur **Langage naturel**, sous le champ de recherche, active ce mode. Il apparaît dès qu'un modèle d'embeddings est choisi (voir ci-dessous).
- La recherche compare le **sens** de votre phrase à celui de chaque fiche : la description entière, et à part sa ligne « Mots-clés », plus parlante pour une question courte.
- Elle tient aussi compte des **mots exacts**, sous toutes leurs formes : « nu » trouve « nue » et « nus », mais pas « nuit ».
- Les **expressions** comptent davantage : si les mots se suivent dans la fiche (« femme nue » pour la recherche « une femme nu »), la photo remonte en tête.
- Les mots de liaison (le, une, est, avec…) sont ignorés, ainsi que la formule de demande : « je cherche une photo de… », « montre-moi… ».
- Les **expressions** courantes restent entières : « gros plan » n'est pas confondu avec « premier plan », et « plan » seul ne compte pas.
- Chaque élément de votre phrase est un **critère** (sujet, cadrage, lieu…). Une photo qui les remplit tous passe devant une photo qui n'en remplit qu'une partie : pour « visage en gros plan », un portrait serré passe devant une danseuse en plan large dont la description mentionne seulement son visage.
- Quelques **synonymes** sont ajoutés : « visage » trouve aussi « portrait », « gros plan » trouve « plan serré », « mer » trouve « océan »…
- Les photos trop éloignées de la meilleure ne sont pas proposées.
- Une étiquette **mots-clés** signale une photo trouvée uniquement grâce aux mots, sans comparaison de sens.
- Si la recherche par le sens ne fonctionne pas (modèle d'embeddings arrêté ou introuvable), un avertissement orange s'affiche sous le champ de recherche. Les résultats viennent alors des mots-clés seuls.

**Curseur de précision.** À côté de l'interrupteur **Langage naturel**, un curseur à cinq crans règle la précision, de **Large** à **Validé IA** :

![Curseur de précision](images/curseur-precision.png)

| Cran | Photos proposées |
|---|---|
| **Large** | Toutes les photos proches par le sens, même celles qui ne remplissent qu'une partie des critères ou où le sujet n'est qu'un décor. |
| **Équilibrée** (par défaut) | Le réglage habituel décrit ci-dessous : critères vérifiés, sujet en décor écarté ou pénalisé. |
| **Précise** | Tous les critères figurent dans l'essentiel de la fiche : son sujet ou ses mots-clés. Un critère cité seulement au détour d'une phrase ne suffit pas : pour « photographies du ciel », une femme « sous un ciel lumineux » ou un randonneur « suggérant un ciel couvert » ne sont pas retenus. |
| **Très précise** | En plus, le sujet principal correspond : ligne « Sujet principal », début de la description ou premiers mots-clés. Un ciel cité en 5e mot-clé après « montagne, randonnée, glacier, cairn » ne compte pas. |
| **Validé IA** | Le modèle d'IA relit **toutes** les photos du cran « Précise », par lots de 25, et ne garde que celles qu'il valide (**✓ IA**). Cela prend quelques secondes par lot, la première fois seulement. Les photos écartées en regardant l'image (**✗ image**) sont retirées. |

Changer de cran ne relance pas la recherche (sauf la relecture par l'IA, une seule fois) : le résultat change aussitôt, et le nombre de photos s'affiche sous le curseur. Le cran choisi est mémorisé.

**Le cadrage dans les descriptions.** Depuis cette version, le modèle d'IA précise le cadrage dans chaque nouvelle description : gros plan, plan rapproché, plan moyen, plan large ou plan d'ensemble. Les recherches comme « visage en gros plan » sont donc plus fiables pour les photos décrites à partir de maintenant. Les descriptions existantes ne changent pas.

**Le sujet principal compte plus que le décor.** Pour « photographies du ciel », une photo dont le ciel est le sujet passe devant un randonneur photographié devant un ciel nuageux. Chaque nouvelle description se termine par une ligne « Sujet principal : … » (par exemple « Sujet principal : randonneur en montagne »), juste avant les mots-clés. Cette ligne pèse lourd dans la recherche, par le sens comme par les mots. Pour les descriptions faites avant cette version, c'est le début de leur première phrase qui tient lieu de sujet, sans les compléments de décor : dans « Une femme est assise…, la tête levée vers le ciel » ou « une scène de festival…, sous un ciel bleu », le ciel n'est pas le sujet. Quand des photos ont le sujet demandé, les autres sont écartées si le modèle d'IA a compris la demande (option ci-dessous), ou nettement pénalisées sinon. Pour leur ajouter la vraie ligne, utilisez **Analyse par l'IA › Description…** (section 4). Après la mise à jour, la première recherche prépare à nouveau toutes les fiches : cela peut prendre quelques minutes.

**Comprendre la demande (option, activée par défaut).** Avant de chercher, le modèle d'IA de l'onglet « Modèle d'IA » analyse votre phrase et en tire le sujet principal, les critères, les exclusions (« sans personne ») et le cadrage. La ligne d'état affiche ce qu'il a compris, par exemple : « Compris : sujet « ciel », critères « ciel » ». Il corrige aussi les fautes de frappe (« photgraphies du ciel »). Cela ajoute une à quelques secondes par recherche ; une même recherche n'est analysée qu'une fois par session. Si le modèle ne répond pas, la recherche utilise les règles habituelles et la ligne d'état le signale. Réglage : **Paramètres › Recherche › Comprendre la demande avec le modèle d'IA**.

**Les éléments vus sur l'image comptent beaucoup.** Si vous avez lancé l'analyse détaillée du contenu (section 4 bis), la recherche cherche aussi dans l'inventaire des éléments visibles, avec un poids fort : un élément de l'inventaire a été vu sur l'image, alors qu'une description peut ne pas le citer. Exemple : « seins » trouve un nu artistique dont la description parle seulement d'« une femme allongée ». Quelques synonymes simples sont reconnus : seins, poitrine et buste ; yeux, regard et œil ; passant, piéton et promeneur ; nu, nudité et dénudé. Le sujet principal reste prioritaire : pour « photographies du ciel », un ciel cité seulement dans l'inventaire d'une photo de randonneur ne la fait pas passer devant les photos du ciel.

**Tous les critères comptent.** Les photos qui remplissent tous les critères de la question passent en premier. Dès qu'il y en a, les autres ne sont proposées que si leur sens est presque aussi proche. Une fiche qui dit le contraire d'un critère est écartée : pour « femme nue », une femme « vêtue d'une jupe » ou « habillée » n'apparaît pas. Les tournures trompeuses sont ignorées : « pieds nus », « tête nue » ou « à l'œil nu » ne comptent pas comme « nu ».

**Affiner avec le modèle d'IA (option).** Dans **Paramètres › Recherche**, cochez **Affiner le classement avec le modèle d'IA**. Le modèle de l'onglet « Modèle d'IA » relit alors les 25 meilleurs résultats et place en tête ceux qui correspondent vraiment à votre description, marqués **✓ IA**. Les autres suivent, par pertinence. C'est plus précis, mais chaque recherche prend quelques secondes de plus.

**Vérifier en regardant les images (option).** Dans **Paramètres › Recherche**, cochez **Vérifier les meilleurs résultats en regardant les images**. Le modèle vision regarde alors chacune des 12 meilleures photos, et pas seulement leur description, et dit si elle correspond vraiment à la recherche. Celles qu'il valide passent en tête, marquées **✓ image**. Celles qu'il écarte passent en fin de liste, marquées **✗ image**. C'est le plus fiable, mais compte quelques secondes par photo.

**La qualité dépend du modèle d'embeddings.** Les descriptions sont en français : choisissez un modèle **multilingue**, comme **bge-m3**. Un modèle surtout entraîné sur l'anglais, comme `nomic-embed-text` v1.5, comprend mal le français et classe moins bien. Le bouton **Tester** vous prévient dans ce cas.

**Ce qu'il faut : un modèle d'embeddings.** Ce petit modèle transforme un texte en une suite de nombres qui en représente le sens. Il peut s'agir du modèle intégré **bge-m3** : téléchargez-le dans **Fichier › Modèles d'IA intégrés…** (section 1 bis). Il peut aussi être servi par **Ollama**, **LM Studio** ou un autre serveur compatible OpenAI. Dans ce cas, c'est le serveur qui télécharge le modèle : une adresse de page Hugging Face ne suffit pas, il faut d'abord récupérer le modèle dans le serveur.

- **Ollama** : `ollama pull bge-m3` (multilingue, recommandé).
- **LM Studio** : dans l'onglet de recherche de modèles, cherchez « bge-m3 » et téléchargez un modèle d'embeddings (il apparaît sous un nom comme `text-embedding-bge-m3`). Si **Tester** indique qu'un modèle ne calcule pas d'embeddings, c'est que LM Studio le charge comme un modèle de chat : prenez une autre version, par exemple la version GGUF.

**Modèle non chargé dans LM Studio.** Si LM Studio répond « No models loaded », c'est que le modèle est téléchargé mais pas chargé en mémoire, et que le chargement automatique de LM Studio (« Just-In-Time model loading », dans les réglages du serveur) est désactivé. PhotoDeepView demande alors lui-même à LM Studio de charger le modèle, puis réessaie : le bouton **Tester** l'indique. Cela demande **LM Studio 0.4 ou plus récent**, et le nom du modèle doit être **exactement** celui que LM Studio connaît : choisissez-le avec **Actualiser la liste** plutôt que de le taper. Sinon, chargez le modèle dans LM Studio (onglet Developer, ou `lms load <modèle>`), ou activez le chargement « Just-In-Time ».

**« Failed to load LLM ».** LM Studio essaie de charger le modèle comme un modèle de chat, pas comme un modèle d'embeddings. C'est le cas de certaines versions MLX de bge-m3. Téléchargez dans LM Studio une version **GGUF** d'un modèle d'embeddings, ou utilisez Ollama (`ollama pull bge-m3`), puis choisissez dans la liste un modèle placé en tête. Le bouton **Tester** donne ce conseil.

Ensuite, choisissez le modèle dans **Paramètres › Recherche** :

![Paramètres de la recherche](images/parametres-recherche.png)

1. Laissez cochée **Utiliser le même serveur que le modèle d'IA**, ou décochez-la pour indiquer un autre serveur ou le modèle intégré (**Type de serveur** « Intégré à PhotoDeepView »). Par exemple, le modèle vision peut tourner sur Ollama et le modèle d'embeddings sur LM Studio.
2. Cliquez sur **Actualiser la liste**. Tous les modèles du serveur sont proposés. Ceux qui sont reconnus comme modèles d'embeddings sont placés en tête : avec LM Studio, ce sont ceux que LM Studio marque comme tels ; avec les autres serveurs, ceux dont le nom l'évoque (« bge », « embed », « e5 »…). Les autres modèles restent dans la liste. Attention : un modèle que LM Studio ne marque pas comme modèle d'embeddings, par exemple une version MLX de bge-m3 comme `bge-m3-8bit`, est chargé comme un modèle de chat et échoue en général (« Failed to load LLM »).
3. Choisissez le modèle, ou tapez son nom exact dans la case, puis cliquez sur **Tester**. Un message confirme qu'il fonctionne, ou explique pourquoi il ne fonctionne pas (modèle introuvable, modèle de chat au lieu d'un modèle d'embeddings…).
4. Cliquez sur **Enregistrer**.

Choisissez « Désactivée » pour ne garder que la recherche par mots-clés. Si le modèle ne répond pas au moment d'une recherche, la recherche se fait par mots-clés et la ligne d'état l'indique. Si vous changez de modèle, toutes les fiches sont préparées à nouveau.

**Préparation.** Chaque fiche doit être « préparée » une fois pour la recherche en langage naturel. C'est automatique : après chaque indexation, et avant chaque recherche pour les fiches nouvelles ou modifiées. La ligne d'état indique la progression. Pour une grande photothèque déjà indexée, la première préparation peut prendre quelques minutes. Vous pouvez la lancer à l'avance avec **Fichier › Préparer la recherche en langage naturel**.

### Recherche avancée

Le bouton **Recherche avancée**, au-dessus de la liste à droite, ajoute des **critères techniques** à la recherche, classique ou en langage naturel :

![Recherche avancée](images/recherche-avancee.png)

- **Appareil** et **objectif** : une partie du nom suffit (« x-t5 », « canon r5 », « 56mm », « 24-70 ») ; les appareils et objectifs de la base sont proposés pendant la saisie ;
- **Focale** (mm), **ouverture** (f/), **ISO** et **vitesse** : de… à…, l'une des deux bornes suffit. Vitesse en secondes ou en fraction : « 1/1000 » (la plus rapide) à « 1/30 » (la plus lente), ou « 2 » pour 2 secondes ;
- **Prise de vue du… au…** : « 2026 », « 2026-05 » ou « 2026-05-01 » ;
- **Orientation** (horizontale, verticale, carrée) et **format** (1:1, 5:4, 4:3, 3:2, 16:9, panoramique), l'orientation EXIF de l'appareil étant prise en compte ;
- **Visages** : avec visages, sans visage (parmi les photos où les visages ont été cherchés), ou avec une personne nommée ;
- **Fichier** : disponible, disque hors ligne, déplacée ou introuvable (voir [section 8 septies](#8-septies-disques-externes-et-fichiers-introuvables)).

**Appliquer** refait la recherche ; **Effacer les critères** les retire. Tant que des critères sont actifs, le bouton passe en couleur et les résume (« Critères : x-t5 · 50 – 60 mm · verticale »). Le champ de recherche peut rester vide : la liste montre alors toutes les photos qui remplissent les critères.

**Écrire les critères dans la recherche.** Les critères techniques écrits sans ambiguïté sont reconnus directement dans le champ : `85 mm` ou `85mm`, `24-70mm`, `f/1.8` ou `f1.8`, `ISO 3200`, `ISO 3200+` (3200 et plus), `ISO 100-400`, `1/1000 s`, `30 s`, `format portrait` (ou `format paysage`, `format carré`, `photos panoramiques`) et `3:2`. Le reste de la phrase est cherché comme d'habitude : `portrait femme 85mm f/1.8` cherche « portrait femme » parmi les photos prises au 85 mm à f/1.8. Le mot « portrait » seul reste un sujet ; seul `format portrait` désigne l'orientation. Un nom de fichier comme `DSCF2345` n'est jamais pris pour un critère.

Ces valeurs viennent des métadonnées EXIF. Les photos indexées avant la 2.6 en profitent aussitôt : elles sont tirées des métadonnées déjà enregistrées, sans relire les fichiers. Une **collection intelligente** enregistre aussi les critères techniques.

### Langage de filtres

Pour des recherches précises et reproductibles, commencez la recherche par un **point d'interrogation** `?`. Ce qui suit est une **requête de filtres** : une liste de conditions sur les métadonnées, les personnes, les mots-clés, les dossiers ou l'état des fichiers, que PhotoDeepView vérifie puis applique exactement, sans IA. Exemple :

```
? personne:Marie et note>=4
```

montre les photos où Marie a été reconnue et qui ont au moins 4 étoiles.

![Requête de filtres](images/requete-filtres.png)

Les mots du langage sont ceux de la langue de l'interface (en français : `personne`, `objectif`, `et`, `ou`, `pas`, `tri`…). Une requête écrite en anglais (`person:Marie and rating>=4`) est toujours acceptée, quelle que soit la langue. Majuscules et accents sont indifférents : `annee=2026` vaut `année=2026`.

#### Une condition

Une condition s'écrit **champ**, **opérateur**, **valeur**, sans espace autour de l'opérateur :

| Opérateur | Sens | Exemple |
|---|---|---|
| `:` | correspond à (texte : contient ; nombre : égal) | `objectif:85`, `iso:3200` |
| `=` | est exactement | `personne=Marie`, `année=2026` |
| `!=` | n'est pas | `type!=raw` |
| `<` `>` `<=` `>=` | plus petit, plus grand… (nombres et dates) | `focale<35`, `date>=2026-05` |
| `~` | contient (texte) | `description~"coucher de soleil"` |

- **Guillemets** : une valeur qui contient des espaces ou des signes du langage se met entre guillemets : `appareil:"Z 8"`, `personne:"Anne-Marie Dupont"`. Pour un guillemet dans la valeur, doublez-le : `nom:"photo ""finale"""`.
- **N'importe quelle valeur** : `*` signifie « a une valeur ». `personne:*` = au moins une personne nommée ; `pas motclé:*` = aucun mot-clé.
- Les textes sont comparés sans tenir compte des majuscules ni des accents : `appareil:xt5`, `appareil:x-t5` et `appareil:X-T5`… cherchent dans le nom de l'appareil.

#### Combiner des conditions

| Écriture | Mot français | Sens |
|---|---|---|
| (espace) ou `&&` | `et` | les deux conditions |
| `\|\|` | `ou` | l'une ou l'autre |
| `!` | `pas`, `sauf`, `non` | le contraire de la condition suivante |
| `( … )` | | regroupe des conditions |

Deux conditions séparées par une simple espace sont reliées par **et**. `et` passe avant `ou` : `a ou b et c` se lit `a ou (b et c)` ; mettez des parenthèses en cas de doute.

#### Trier

`tri:champ+` (croissant) ou `tri:champ-` (décroissant), à la fin de la requête. Champs de tri : `date`, `nom`, `note`, `iso`, `focale`, `ouverture`, `vitesse`, `visages`, `largeur`. Les photos sans valeur viennent toujours en dernier. Sans tri, les photos les plus récemment indexées viennent en premier.

#### Les champs

| Champ (synonymes) | Type | Exemples |
|---|---|---|
| `appareil` (`boîtier`) | texte : marque et modèle | `appareil:"Z 8"`, `appareil:fujifilm` |
| `objectif` (`optique`) | texte : modèle, focale | `objectif:56mm`, `objectif:"24-70"` |
| `focale` | nombre (mm) | `focale:85`, `focale<35`, `focale>=200mm` |
| `focale35` (`équivalent`) | nombre (mm, équivalent 24×36) | `focale35:50` |
| `ouverture` (`diaphragme`) | nombre | `ouverture<=2.8`, `ouverture:f/1.8` |
| `iso` | nombre | `iso>=3200`, `iso:100` |
| `vitesse` (`pose`) | durée | `vitesse<=1/1000`, `vitesse>=1s` |
| `note` (`étoiles`) | 0 à 5 | `note>=4`, `note=0` |
| `étiquette` (`couleur`) | texte : étiquette de couleur | `étiquette:rouge` |
| `largeur`, `hauteur` | pixels | `largeur>=6000` |
| `orientation` (`format`) | `paysage`, `portrait`, `carré`, `panoramique` | `orientation:portrait` |
| `ratio` (`proportions`) | proportions | `ratio:3:2`, `ratio:16:9`, `ratio:panoramique` |
| `date` (`prise`) | jour, mois ou année de prise de vue | `date:2026-05`, `date>=2025-12-24` |
| `année` (`an`) | année de prise de vue | `année=2026`, `année<2020` |
| `mois` | 1 à 12 ou son nom | `mois:juillet`, `mois>=6` |
| `personne` (`qui`) | nom d'une personne reconnue | `personne:Marie`, `personne:*` |
| `visages` | nombre de visages | `visages>=3`, `visages=0` |
| `motclé` (`mot-clé`, `mc`) | mot-clé (sous-mots-clés compris) | `motclé:Voyage`, `motclé~ital` |
| `série` | série ou projet | `série:"Expo 2026"` |
| `catalogue` (`lightroom`) | catalogue Lightroom | `catalogue:Mariages`, `catalogue:*` |
| `emplacement` (`dossier`) | dossier, sous-dossiers compris | `emplacement:"D:\Photos\2026"`, `emplacement~vacances` |
| `nom` (`fichier`) | nom du fichier | `nom:DSCF`, `nom=IMG_0001.JPG` |
| `type` | `raw`, `jpeg`, `heic`, `autre` | `type:raw` |
| `état` | `disponible`, `horsligne`, `déplacée`, `introuvable` | `état:horsligne` |
| `description` | texte de la description | `description~"chapeau de paille"` |
| `éléments` (`contenu`) | éléments repérés par l'IA ([section 4 bis](#4-bis-lanalyse-détaillée-du-contenu)) | `éléments:vélo` |
| `décrite` | `oui`, `non` : décrite par l'IA | `décrite:non` |
| `corrigée` (`modifiée`) | `oui`, `non` : fiche corrigée à la main | `corrigée:oui` |
| `gps` (`localisée`) | `oui`, `non` : coordonnées GPS | `gps:non` |
| `modèle` | modèle d'IA qui a rédigé la description | `modèle:qwen`, `modèle!="gemma-3-27b"` |
| `proposition` | `oui`, `non` : nouvelle description à comparer ([section 4](#comparer-les-descriptions-entre-modèles)) | `proposition:oui` |
| `nature` | `photo`, `illustration`, `dessin` (ou `peinture`), `capture`, `document`, `ia`, `inconnue` ([section 4](#photo-illustration-ou-dessin--la-nature-de-limage)) | `nature:photo`, `pas nature:photo` |

`personne:` et `motclé:` demandent le nom exact (sans tenir compte des majuscules et accents) ; utilisez `~` pour une partie du nom : `personne~mar` trouve Marie et Martin. `motclé:Voyage` trouve aussi les photos des sous-mots-clés (« Voyage › Italie »).

#### Exemples simples

| Requête | Ce qu'elle montre |
|---|---|
| `? note>=4` | les photos de 4 ou 5 étoiles |
| `? personne:Marie` | les photos où Marie est reconnue |
| `? objectif:85` | les photos prises avec un objectif dont le nom contient « 85 » |
| `? iso>=6400` | les photos en haute sensibilité |
| `? année=2025` | les photos prises en 2025 |
| `? type:raw` | les fichiers RAW |
| `? décrite:non` | les photos pas encore décrites par l'IA |
| `? gps:non` | les photos sans coordonnées GPS |
| `? état:introuvable` | les photos dont l'original n'est plus à sa place |
| `? visages=0 tri:date-` | les photos sans visage, de la plus récente à la plus ancienne |
| `? nature:photo` | les vraies photos, sans les illustrations, dessins, captures d'écran ni images IA |

#### Exemples plus complexes

| Requête | Ce qu'elle montre |
|---|---|
| `? objectif:85mm et iso>=3200` | portraits au 85 mm en faible lumière |
| `? personne:Marie et note>=4 pas motclé:mariage` | les meilleures photos de Marie, hors mariages |
| `? appareil:"Z 8" et (focale<35 ou orientation:paysage) tri:date-` | grand-angle ou photos horizontales prises au Nikon Z 8, les plus récentes d'abord |
| `? visages>=1 et pas personne:*` | photos avec des visages qu'aucun nom n'identifie encore : idéal pour la fenêtre Personnes |
| `? date>=2026-06 et date<=2026-08 et motclé:Italie et note>=3` | le meilleur de l'été 2026 en Italie |
| `? (personne:Marie ou personne:Paul) et pas visages>2` | Marie ou Paul, sans les photos de groupe |
| `? état:horsligne et type:raw et année<2020` | les anciens RAW restés sur un disque débranché |
| `? emplacement~vacances et pas série:* tri:nom+` | les photos des dossiers de vacances pas encore classées en série, par nom |
| `? catalogue:* et décrite:non` | les photos d'un catalogue Lightroom qui attendent encore leur description |
| `? orientation:portrait et ratio:4:5 et note=5` | les verticales 4:5 de 5 étoiles, prêtes pour Instagram |
| `? mois:décembre et description~"neige"` | les photos de décembre dont la description parle de neige |
| `? ouverture<=1.8 et vitesse<=1/2000 tri:ouverture+` | photos à grande ouverture et vitesse rapide, des plus ouvertes aux moins ouvertes |
| `? (nature:ia ou nature:illustration) et pas type:raw` | les images générées par IA et les illustrations mélangées aux photos |

#### Combiner avec la recherche en langage naturel

Après une barre verticale `|`, écrivez une recherche ordinaire : elle ne porte que sur les photos qui remplissent les filtres.

```
? année=2026 et personne:Léa | enfants qui jouent sur la plage
```

cherche « enfants qui jouent sur la plage », en langage naturel si elle est activée, parmi les photos de 2026 où Léa est reconnue. Une barre double `||` reste le « ou » du langage de filtres. Les critères de la **Recherche avancée** s'ajoutent aux filtres quand ils sont actifs.

#### Saisie assistée et aide

- Pendant la saisie, une liste propose les **champs**, les **mots du langage** et les **valeurs connues** de la base (noms des personnes, appareils, objectifs, mots-clés, séries, catalogues, dossiers) ; ↑ et ↓ choisissent, **Tab** ou **Entrée** insère, **Échap** ferme la liste.
- Une erreur est signalée sous le champ, avec l'endroit en cause : `iso>=beaucoup` donne « Un nombre est attendu » et la ligne propose un exemple. La requête n'est pas lancée tant qu'elle contient une erreur.
- Le bouton **?** dans le champ ouvre l'aide : des exemples prêts à essayer (bouton **Essayer**), les opérateurs et la liste des champs.

![Saisie assistée](images/auto-completion.png)

![Aide du langage de filtres](images/aide-filtres.png)

#### Mes requêtes

Le bouton **★** à droite du champ de recherche garde vos requêtes :

- **Enregistrer la requête affichée…** lui donne un nom (« Meilleures de Marie »). Un nom déjà utilisé est remplacé.
- Chaque requête enregistrée a son sous-menu : **Afficher** la relance, **Créer une collection intelligente** en fait une [collection](#collections-intelligentes), **Ajouter aux priorités de l'IA** en fait une règle de [priorité de description](#priorités-de-la-description-par-lia), **Supprimer** l'efface.

![Mes requêtes](images/mes-requetes.png)

Les requêtes sont enregistrées sous une forme indépendante de la langue : passez l'interface en anglais et `personne:Marie et note>=4` s'affiche `person:Marie and rating>=4`. Elles font partie de la [sauvegarde du travail humain](#sauvegarde-du-travail-humain). Une règle de priorité de l'IA peut aussi contenir directement une requête de filtres (champ **Requête de filtres** de la règle).

#### Sécurité

Une requête de filtres ne peut que **lire** la base, jamais la modifier :

- elle est entièrement analysée et vérifiée avant d'être exécutée : seuls les champs, opérateurs et mots de la liste ci-dessus sont acceptés, et chaque valeur doit avoir le bon type (un nombre pour `iso`, une date pour `date`…) ;
- les valeurs ne sont jamais insérées dans une commande de la base : elles lui sont passées à part, comme de simples données. Taper `nom:"'; DROP TABLE photos; --"` cherche simplement un fichier qui porterait ce nom ;
- la requête s'exécute sur une connexion en **lecture seule** ;
- une requête est limitée à 1000 caractères, 40 conditions et 8 niveaux de parenthèses ; elle est arrêtée au-delà de 5 secondes et donne au plus 100 000 photos ;
- les requêtes enregistrées, celles d'une collection, d'une règle de priorité ou d'une sauvegarde importée sont vérifiées de nouveau à chaque chargement ; une requête invalide est ignorée.

Il n'y a pas de mode « SQL » : on ne peut pas écrire de commande directe pour la base.

### Filtrer par emplacement

Quand vous indexez plusieurs dossiers ou disques (par exemple `C:\Photos` et `G:\Archives`), ou un site web, le bouton **Emplacements** au-dessus de la liste, à droite, choisit ceux dont les photos sont affichées. Il ouvre une liste avec une case par emplacement : chaque dossier de la liste à indexer (📁), chaque site web (🌐) et, s'il y en a, **Autres emplacements** (photos d'un dossier retiré de la liste, ou d'une base venue d'un autre ordinateur). Chaque ligne indique son nombre de photos, et **hors ligne** quand le disque n'est pas branché.

- Décochez un emplacement pour masquer ses photos : décochez `G:\Archives` pour ne voir que les photos de `C:\Photos`.
- **seulement**, à droite d'une ligne, ne garde que cet emplacement.
- **Tout afficher** coche tout.

![Filtre Emplacements](images/filtre-emplacements.png)

Le bouton indique « Emplacements : 1 sur 3 » et passe en couleur tant qu'un filtre est actif. Le filtre s'applique tout de suite à la recherche classique et à la recherche en langage naturel (sans relancer l'IA), aux photos semblables et aux listes affichées par les autres fenêtres (couleur, frise, personnes, séries…), qui indiquent combien de photos il masque. Une **collection intelligente** enregistre aussi le filtre : par exemple « Plages » limitée au disque C. À l'ouverture de l'application, toutes les cases sont cochées.

### Collections intelligentes

Une collection est une **recherche enregistrée sous un nom**, par exemple « Nus en noir et blanc » ou « Fuji 2025 ».
- **Créer** : faites une recherche, en langage naturel ou classique, puis cliquez sur **Enregistrer…** à côté de « Collections » et donnez-lui un nom. La collection garde le texte, le type de recherche, la précision choisie, le filtre **Emplacements** (si une case est décochée) et les critères de la **recherche avancée**.
- **Ouvrir** : choisissez-la dans la liste **Collections**. La recherche est refaite à chaque fois, donc la collection **se met à jour toute seule** avec les photos indexées, décrites ou analysées depuis.
- **Modifier** : ouvrez-la, changez la recherche, puis enregistrez-la sous le même nom. La recherche est remplacée.
- **Supprimer** : choisissez-la, puis cliquez sur **✕**. Seule la recherche enregistrée est supprimée, jamais les photos.

Les collections sont enregistrées dans la base ouverte : chaque base a les siennes.

### Recherche par mots-clés

Désactivez l'interrupteur **Langage naturel** pour retrouver la recherche classique. Elle filtre la liste **pendant que vous tapez** : inutile d'appuyer sur Entrée.

- **Nom de fichier et chemin** : tapez n'importe quelle partie du nom ou du dossier. `3548` trouve `_DSF3548.RAF`, `DSF35` aussi, et `Été 2024` trouve les photos de ce dossier. L'appareil photo est aussi cherché.
- **Description, mots-clés, éléments visibles et réponses du chat** : tapez le début d'un mot. `eglis` trouve « église », `sein` trouve un inventaire qui contient « seins ».
- **Plusieurs mots** : chaque mot doit se retrouver dans la photo. Exemple : `plage coucher`, ou `2024 chien`.
- Les accents et les majuscules ne comptent pas.
- Le nombre de photos trouvées s'affiche sous le champ. La liste contient toutes les photos trouvées, sans limite : les fiches ne sont lues que pour les lignes affichées, par paquets de 200.
- Le bouton **✕** dans le champ efface la recherche et réaffiche toute la base. Un champ vide affiche aussi toute la base.

En langage naturel, la recherche ne part qu'avec **Entrée** ou le bouton **Rechercher**, car elle fait travailler les modèles d'IA. Vider le champ réaffiche toute la base.

## 3 bis. Visionneuse plein écran et diaporama

Pour regarder vos photos en grand, **double-cliquez** sur une photo de la liste ou de la grille, appuyez sur **Entrée**, ou faites un clic droit › **Afficher en plein écran**. Pour un diaporama, choisissez clic droit › **Lancer le diaporama**, ou **Fichier › Diaporama…**.

La visionneuse parcourt **la liste affichée** (le résultat de la recherche ou de la collection en cours), à partir de la photo sélectionnée. Elle montre la photo d'origine réduite à la taille de l'écran (pour un RAW, le grand aperçu JPEG de l'appareil), avec en haut à gauche le nom, la date, l'appareil et la description.

| Touche | Action |
|---|---|
| **→** ou **←** (ou clic gauche, clic droit sur l'image) | photo suivante ou précédente |
| **Espace** | lancer ou mettre en pause le diaporama |
| **I** | afficher ou masquer les informations |
| **F** | plein écran ou fenêtre |
| **Début**, **Fin** | première ou dernière photo |
| **Échap** | fermer |

La barre en bas de l'écran reprend ces commandes et règle la **durée de chaque photo** du diaporama (2 à 60 secondes, 5 par défaut ; le choix est mémorisé). Pendant le diaporama, elle se cache après quelques secondes et revient dès que vous bougez la souris. Arrivé à la dernière photo, le diaporama recommence au début.

La visionneuse ne fait que lire : les photos ne sont jamais modifiées.

![Visionneuse](images/visionneuse.png)

## 3 ter. Rechercher par image

Pour retrouver des photos qui **ressemblent** à une autre, par la composition, la lumière ou l'ambiance, sans avoir à les décrire :

- **Clic droit sur une photo › Photos semblables** : la photo sélectionnée sert de référence.
- **Fichier › Chercher par image…** : choisissez un fichier image, qu'il soit dans la base ou non (une photo reçue, un tirage scanné, une image d'inspiration).
- **Glissez une image** depuis le Finder, l'Explorateur ou un autre logiciel et déposez-la sur la liste des photos.

La liste montre alors les 200 photos les plus semblables, de la plus proche à la moins proche, avec leur ressemblance en pourcentage. Un bandeau violet rappelle la photo de référence et propose de choisir **ce qui compte** :

| Mode | Compare surtout |
|---|---|
| **Ensemble** (par défaut) | un peu de tout : couleurs, composition, lumière, matière et, si la recherche en langage naturel est prête, le sujet décrit par l'IA |
| **Composition** | la disposition des masses claires et sombres et le format (horizon, sujet au centre ou sur le côté, portrait ou paysage) |
| **Lumière** | l'exposition, le contraste et la répartition des tons (photo claire et douce, ou sombre et contrastée) |
| **Couleurs et ambiance** | la palette (teintes, saturation, noir et blanc) et la lumière |
| **Sujet (descriptions)** | uniquement ce que racontent les descriptions de l'IA, quel que soit l'aspect de l'image |

Le bouton **✕** du bandeau (ou celui du champ de recherche) réaffiche toute la base. Une nouvelle recherche classique ou en langage naturel quitte aussi la recherche par image. Toutes les actions habituelles restent possibles sur les résultats : fiche, visionneuse, export, clic droit.

**Tout se passe sur l'ordinateur.** La ressemblance visuelle n'utilise pas l'IA : PhotoDeepView calcule pour chaque photo une **signature visuelle** (répartition des couleurs, plan de l'image en 8 × 8 zones, histogramme des tons, orientation et densité des contours), en même temps que l'empreinte des doublons. Une image choisie ou déposée est seulement lue : elle n'est ni copiée, ni ajoutée à la base. Le mode **Sujet** ne marche qu'avec une photo de la base déjà décrite, et il faut que la recherche en langage naturel soit préparée (section 3).

**Photos indexées avant la version 1.4.** Elles n'ont pas encore de signature visuelle et ne peuvent pas être proposées : le bandeau indique leur nombre et propose **Calculer maintenant**. Le calcul tourne en tâche de fond, sans IA, avec le bandeau habituel (Pause, Arrêter), puis la liste se met à jour. Le bouton **Calculer les empreintes manquantes** de la fenêtre des doublons et une nouvelle indexation les calculent aussi.

![Photos semblables à une photo de référence](images/photos-semblables.png)

## 3 quater. Rechercher par couleur

Pour retrouver des photos où une **couleur domine** (le bleu d'un ciel d'été, les tons roux de l'automne, un fond blanc) : **Fichier › Chercher par couleur…**.

![Chercher par couleur](images/recherche-couleur.png)

- **Cliquez sur une pastille** de la palette (rouge, orange, jaune, vert clair, vert, turquoise, bleu ciel, bleu, bleu nuit, violet, rose, marron, beige, blanc, gris, noir) : la recherche part tout de suite.
- Ou **tapez un code #RRGGBB** dans « Code de la couleur : », puis cliquez sur **Rechercher** (ou appuyez sur Entrée).
- Le curseur **part minimale** (de 5 à 60 %, 15 % par défaut) fixe la part de l'image que la couleur doit au moins occuper : plus elle est haute, plus la couleur doit dominer.

Les photos trouvées s'affichent dans la liste de la fenêtre principale (résumé « couleur … »), classées par part décroissante. Chacune porte un badge **« NN % »** : la part de l'image couverte par cette couleur. Les couleurs proches comptent aussi (la distance est mesurée comme l'œil la perçoit, dans l'espace CIELAB). Toutes les actions habituelles restent possibles sur les résultats : fiche, visionneuse, export, clic droit.

![Photos où la couleur domine](images/resultats-couleur.png)

**Tout se passe sur l'ordinateur.** Les couleurs dominantes (jusqu'à 6 par photo, avec leur part) sont mesurées sans IA, sur l'image réduite, pendant l'indexation, en même temps que l'empreinte visuelle. Rien n'est envoyé nulle part.

**Photos indexées avant la version 1.8.** Elles n'ont pas encore leurs couleurs : la fenêtre indique leur nombre et propose **Calculer maintenant**. Le calcul est le même que celui des empreintes pour les doublons (section 8 bis) : il tourne en tâche de fond, et le bouton « Calculer maintenant » de la fenêtre des doublons le complète aussi.

## 3 quinquies. Frise chronologique

Pour voir **combien de photos** vous avez prises, année après année, et naviguer dans le temps : **Fichier › Frise chronologique…**.

![Frise chronologique](images/frise.png)

- Le graphique en barres montre le nombre de photos **par année**. Les années vides entre la première et la dernière sont conservées, pour que les trous se voient.
- **Cliquez sur une barre** pour voir les **mois** de cette année, puis sur un mois pour voir ses **jours**. Un clic sur un jour affiche ses photos dans la fenêtre principale.
- **Double-cliquez sur une barre** (année, mois ou jour) pour afficher ses photos dans la fenêtre principale, de la plus ancienne à la plus récente.
- **↑ Niveau au-dessus** remonte d'un niveau ; **Afficher la période** montre les photos de toute l'année ou de tout le mois affiché ; **Sans date : N** affiche les photos qui n'ont pas de date de prise de vue.
- Survolez une barre pour lire « période : N photo(s) ».

Les dates sont celles de la prise de vue, à l'heure de l'appareil. La frise est en lecture seule : elle ne modifie rien.

## 4. La fiche d'une photo

Cliquez sur une photo pour ouvrir sa fiche (onglet **Fiche**). Elle montre :

- un aperçu de l'image et son chemin ;
- le **rendu** : Couleur, Noir et blanc ou Viré (monochrome teinté) ;
- la **nature** de l'image : Photo, Illustration, Dessin ou peinture, Capture d'écran, Document scanné ou Image générée par IA (voir plus bas) ;
- la **description**, avec le **modèle** qui l'a rédigée, la date et le **prompt** utilisé ;
- la date de prise de vue, l'appareil, la latitude et la longitude ;
- les **catalogues Lightroom** qui contiennent la photo (voir la section 6) ;
- les **réponses enregistrées depuis le chat**, chacune avec son modèle, sa date et son prompt.

![Fiche d'une photo](images/fiche.png)

La ligne **Couleurs :** montre les couleurs dominantes de la photo sous forme de pastilles rondes ; survolez-en une pour lire son code et sa part de l'image.

Tous ces champs sont modifiables : corrigez-les, puis cliquez sur **Enregistrer la fiche**. Vos modifications sont conservées lors des indexations suivantes. Les réponses du chat peuvent aussi être corrigées ou supprimées.

**Modèle et prompt.** Sous la description, la fiche indique quel modèle l'a rédigée, quand, et le prompt (la consigne) qui lui a été envoyé. Si vous avez modifié la fiche à la main ensuite, une mention le signale. Pour les descriptions rédigées avant la version qui enregistre le prompt, le prompt est indiqué « non enregistré ».

### Analyse par l'IA (clic droit)

Sélectionnez une ou plusieurs photos dans la liste (Cmd/Ctrl ou Maj + clic), faites un clic droit, puis ouvrez **Analyse par l'IA** :

| Commande | Effet |
|---|---|
| **Description…** | rédige ou refait la description |
| **Contenu détaillé…** | dresse l'inventaire des éléments visibles ([section 4 bis](#4-bis-lanalyse-détaillée-du-contenu)) |
| **Description + contenu détaillé…** | fait les deux, l'un après l'autre |
| **Comparer avec le modèle actuel…** | propose de nouvelles descriptions sans rien remplacer ([ci-dessous](#comparer-les-descriptions-entre-modèles)) |
| **Revenir à la version précédente…** | annule la dernière analyse des photos choisies |
| **Décrire en priorité les photos sans description** | décrit ces photos avant les autres |

Les photos peuvent être déjà décrites ou non.

![Analyse par l'IA](images/analyse-ia.png)

**La fenêtre.** Elle indique ce qui existe déjà et quel modèle l'a fait. Vous choisissez ensuite :

- **Le modèle à utiliser** : celui des Paramètres est proposé en premier, puis les autres modèles du serveur principal et les modèles intégrés installés. Ce choix ne change pas vos Paramètres.
- **Les photos à traiter** : **Seulement ce qui manque ou vient d'un autre modèle** (proposé quand c'est utile) ou **Tout mettre à jour**.

Puis cliquez sur **Lancer**.

**Plusieurs serveurs d'IA.** Seul le modèle choisi travaille. S'il est réglé sur plusieurs serveurs, ils se partagent les photos. Des serveurs avec des modèles différents ne travaillent ensemble que si vous choisissez **Tous les serveurs en parallèle**.

- La description utilise le prompt de **Paramètres › Prompts** (section 10). Le prompt, le modèle et la date sont enregistrés dans la fiche. Les réponses du chat et les autres champs ne changent pas.
- **Ce que vous avez corrigé à la main est protégé.** Pour le remplacer aussi, cochez **Remplacer aussi ce qui a été corrigé à la main** (décochée au départ).
- L'analyse se suit dans le bandeau bleu. **Pause** et **Arrêter** restent disponibles ; les photos déjà traitées sont enregistrées.
- Si vous modifiez et enregistrez une fiche pendant que le modèle la décrit, votre modification l'emporte : la réponse du modèle est ignorée pour cette photo.

**Revenir à la version précédente.** La description ou le contenu détaillé remplacé est gardé (5 versions au plus par photo). **Analyse par l'IA › Revenir à la version précédente…** remet la version d'avant la dernière analyse, les deux ensemble s'ils ont été refaits ensemble. La version actuelle est gardée aussi : la même commande la remet.

Pour essayer un **autre modèle** sans rien remplacer, utilisez plutôt la comparaison ci-dessous.

### Comparer les descriptions entre modèles

Vous passez d'un modèle d'IA à un autre (par exemple de `qwen3-vl-8b` à un modèle plus grand) ? Avant de tout redécrire, voyez ce que le nouveau modèle ferait, photo par photo, et ne gardez que ce qui est mieux. **Fichier › Comparer les descriptions entre modèles…** (ou clic droit sur des photos › **Comparer avec le modèle actuel…**) ouvre la fenêtre de comparaison.

![Comparer les descriptions](images/comparer-descriptions.png)

1. **Choisir les photos.** Le haut de la fenêtre rappelle le modèle actuel (Paramètres › Modèle d'IA). La liste **Photos à comparer** propose : les photos **décrites par un autre modèle** que l'actuel, les **photos sélectionnées**, les **photos affichées** (le résultat d'une recherche ou d'une [requête de filtres](#langage-de-filtres), par exemple `? modèle:llava et note>=4`), ou les photos décrites par un modèle précis. Seules les photos déjà décrites comptent. Les fiches **corrigées à la main** sont laissées de côté, sauf si vous cochez **Inclure les fiches corrigées à la main**.
2. **Rédiger les propositions.** Le modèle actuel décrit ces photos, comme une indexation (suivie dans la fenêtre principale, avec **Pause** et **Arrêter**). Ses réponses sont gardées comme **propositions** : **aucune fiche n'est modifiée**. Une réponse identique à la description en place est ignorée.
3. **Comparer.** Chaque proposition apparaît dans la liste, avec le pourcentage de texte commun et les deux modèles ; triez par **les plus différentes d'abord** ou par nom. À droite : la vignette, la **description en place** (texte retiré barré sur fond rouge) et la **proposition** (texte ajouté sur fond vert), côte à côte.
4. **Choisir.** Pour une photo : **Prendre la nouvelle** ou **Garder l'ancienne**. Par lot : cochez des propositions (**Tout cocher**, **Cocher les fiches non corrigées**), puis **Prendre les nouvelles (cochées)** ou **Garder les anciennes (cochées)**.

**Vos résultats validés sont protégés :**

- une fiche **corrigée à la main** n'est **jamais remplacée par lot** : elle est signalée « corrigée à la main » et ne se remplace qu'une par une, après confirmation (vos autres corrections, date, appareil, position, sont gardées) ;
- si la description a changé depuis la proposition (correction, nouvelle description, chat), la proposition est marquée **dépassée** et ne peut plus être prise ;
- chaque description remplacée est gardée dans un **historique** (les 5 dernières par photo) : **Revenir en arrière** remet le dernier lot remplacé (accepté ici, ou refait par **Analyse par l'IA › Description…**), puis le précédent, etc. Une fiche modifiée depuis n'est pas touchée.

Les propositions restent en attente d'une session à l'autre. Dans le langage de filtres, `proposition:oui` montre les photos qui en ont une, et `modèle:qwen` celles dont la description vient d'un modèle donné. Après un changement de modèle dans les Paramètres, la ligne d'état indique combien de photos ont été décrites par un autre modèle.

**Le rendu (couleur ou noir et blanc)** est détecté automatiquement en analysant les couleurs de l'image. Si la détection se trompe, choisissez la bonne valeur dans la liste « Rendu » et enregistrez.

### Photo, illustration ou dessin : la nature de l'image

PhotoDeepView distingue une **vraie photo** d'une image d'une autre origine : **Illustration** (graphisme, dessin numérique, logo), **Dessin ou peinture** (fait à la main), **Capture d'écran**, **Document scanné** et **Image générée par IA**. Quand rien ne permet de trancher, la nature reste **Inconnue**. Une pastille l'affiche en tête de fiche, à côté du rendu.

Trois indices sont combinés, du plus fiable au plus fin :

1. **Les métadonnées**, pendant la passe rapide, sans IA. Une photo a presque toujours un **appareil photo dans l'EXIF** (marque, modèle, vitesse, ouverture, ISO) ; un **fichier RAW** est toujours une photo. Le **type de source IPTC** et la **signature C2PA** (Content Credentials) que posent Adobe Firefly, Photoshop, ChatGPT ou certains appareils disent si l'image a été générée par IA. Le **logiciel créateur** trahit souvent l'origine : Procreate, Illustrator, Inkscape, Krita (illustration), Rebelle, ArtRage (peinture), Midjourney, Stable Diffusion (image IA), un logiciel de scanner (document). Un nom de fichier « Capture d'écran… » ou « Screenshot… », ou un PNG sans appareil à la taille exacte d'un écran, désigne une capture d'écran.
2. **Le modèle d'IA**, pendant la description. Le prompt lui demande d'ajouter une dernière ligne « NATURE: » : photo, illustration, drawing (dessin ou peinture), screenshot, document ou ai. Cette ligne est retirée de la description enregistrée. C'est le seul indice qui reconnaît une photo dont l'EXIF a été effacé, ou un dessin scanné. Un prompt personnalisé reçoit cette demande automatiquement (sauf s'il contient déjà « NATURE: »).
3. **Une analyse locale de l'image**, sans IA : les dessins et graphismes ont des aplats de couleur et peu de nuances, une page de document est claire avec des traits sombres, une photo a beaucoup de nuances. C'est l'indice le plus faible : il ne compte que si les autres ne disent rien.

L'indice le plus sûr l'emporte, et la confiance monte quand deux indices disent la même chose. Sous les champs de la fiche, une ligne donne la nature retenue, sa confiance et sa raison, par exemple « Photo · 85 % · métadonnées : appareil photo dans l'EXIF (FUJIFILM X-T5) ». Un appareil photo dans l'EXIF l'emporte sur l'avis du modèle : la photo d'un tableau reste une photo.

**Corriger.** Choisissez une autre valeur dans la liste **Nature** puis **Enregistrer la fiche** : votre choix est gardé, même après une réindexation ou une nouvelle description, et fait partie de la [sauvegarde du travail humain](#sauvegarde-du-travail-humain). Tant que vous n'avez rien choisi, la liste affiche **Automatique** suivi de la nature détectée, par exemple « Automatique (Photo) » ; choisir **Automatique** rend la main aux indices.

**Nature non déterminée.** Une photo sans appareil dans l'EXIF, sans logiciel connu et pas encore décrite par l'IA reste « non déterminée » : la passe rapide ne relit pas les images des photos déjà indexées. Au démarrage, PhotoDeepView propose une fois d'analyser ces images (version réduite, fichiers non modifiés) : **Analyser maintenant**, **Plus tard** (redemandé au prochain démarrage) ou **Ne plus proposer**. La même analyse se lance à tout moment par **Fichier › Déterminer la nature des photos (analyse des images)…**. Une image sans indice net après l'analyse reste « non déterminée », sans être réanalysée.

**Photos déjà indexées.** Au démarrage, PhotoDeepView classe en arrière-plan les photos indexées avant la version 2.10, d'après les métadonnées déjà enregistrées dans la base : aucun fichier n'est relu et il n'y a rien à relancer. L'analyse locale de l'image ne se fait que pour les photos nouvelles ou modifiées, et l'indice du modèle d'IA arrive avec les nouvelles descriptions.

**Chercher.** Dans le [langage de filtres](#langage-de-filtres), `? nature:photo` montre les vraies photos et `? pas nature:photo` tout le reste ; les valeurs sont `photo`, `illustration`, `dessin` (ou `peinture`), `capture`, `document`, `ia` et `inconnue`. Le champ marche aussi dans les [priorités de la description](#priorités-de-la-description-par-lia) (par exemple « Décrire d'abord les vraies photos ») et l'attribut **Nature de l'image** (groupe Divers) dans les exports.

## 4 bis. L'analyse détaillée du contenu

La description raconte la photo en quelques phrases. Elle ne cite pas toujours chaque détail : une description de nu artistique peut parler d'« une femme allongée » sans nommer les parties du corps visibles. L'**analyse détaillée du contenu** demande au modèle vision de faire l'**inventaire de tout ce qui est visible**, rangé par catégorie :

| Catégorie | Exemples |
|---|---|
| Personnes | femme, homme, enfant, couple, foule, passants |
| Corps | visage, yeux, bouche, cheveux, mains, dos, jambes, pieds, seins |
| Vêtements et accessoires | chapeau, robe, lunettes, bijoux, ou « nu » |
| Animaux | chat, chien, oiseau |
| Objets | téléphone, livre, vélo, table |
| Nature et ciel | ciel, nuages, soleil, lune, montagne, arbres, mer |
| Lieu et architecture | rue, plage, studio, église, intérieur |
| Véhicules | voiture, bateau, vélo |
| Autres | texte, enseigne, reflet, ombre |

**Lancer l'analyse.**
- **Sur quelques photos** : sélectionnez-les dans la liste, faites un clic droit, puis **Analyse par l'IA › Contenu détaillé…**. La fenêtre permet de choisir le modèle, y compris pour refaire un contenu détaillé existant ([section 4](#analyse-par-lia-clic-droit)).
- **Sur toute la base** : **Fichier › Analyser le contenu de toute la base…**. Seules les photos qui n'ont pas encore d'inventaire sont traitées : après un arrêt, la même commande reprend là où elle s'était arrêtée.
- **Pendant l'indexation** : cochez l'option dans **Paramètres › Modèle d'IA** (section 10).

L'analyse se fait en tâche de fond, suivie dans le bandeau bleu en haut de la fenêtre (section 2). Comptez à peu près le temps d'une description par photo. Elle continue jusqu'au bout, même si vous cherchez ou ouvrez des fiches pendant ce temps : seuls **Pause** et **Arrêter** l'interrompent, et les photos déjà analysées restent enregistrées. À la fin, la recherche en langage naturel est mise à jour automatiquement.

**Quelle image est envoyée au modèle ?** Jamais la vignette de la liste. PhotoDeepView part de la photo d'origine, la remet à l'endroit, et la réduit à **1536 pixels de côté long** par défaut (réglable dans **Paramètres › Modèle d'IA**, de 512 à 4096, ou à côté du bouton d'indexation). Pour un RAW, c'est le plus grand aperçu JPEG enregistré par l'appareil, en pleine taille. C'est la même image que pour la description et le chat.

**Le prompt de l'analyse.** La consigne envoyée au modèle se modifie dans **Paramètres › Prompts** (section 10), bloc **Consigne de l'analyse détaillée (éléments visibles)**. Depuis la version 1.9.3, le prompt par défaut explique le contexte (catalogue privé d'un photographe professionnel, photos artistiques dont des nus d'adultes, utilisées seulement pour retrouver les images : description exacte et complète, sans censure). Dans « Corps », il demande de nommer précisément seins, tétons, fesses, pubis et sexe (féminin ou masculin) quand ils sont visibles, sans mots vagues comme « torse », « buste » ou « silhouette ». Dans « Vêtements », il demande d'indiquer « nu intégral » ou « nu partiel » et ce qui est nu (« seins nus », « fesses nues »). Les éléments restent enregistrés en français. Le prompt complet envoyé est enregistré avec chaque analyse. Pour appliquer un nouveau prompt à des photos déjà analysées, sélectionnez-les, faites un clic droit, puis **Analyse par l'IA › Contenu détaillé…** : la commande sur toute la base ne traite que les photos pas encore analysées.

**Si une photo échoue.** Le modèle doit répondre par une liste courte : au plus 12 éléments par catégorie, sans répétition. PhotoDeepView limite aussi la longueur de sa réponse, pour qu'un modèle qui se met à répéter la même liste s'arrête vite. Une réponse coupée est lue quand même, en gardant les éléments déjà écrits. Une photo n'est jamais analysée en boucle :
- si le modèle ne répond pas à temps, elle est réessayée au plus trois fois ;
- si sa réponse est illisible ou si les trois essais échouent, elle est marquée « échec d'analyse » et la tâche passe à la suivante.

Le bandeau indique la photo en cours (« Photo 12 sur 227 »), le numéro d'essai et le nombre d'échecs. La fiche donne la raison de l'échec. **Analyser le contenu de toute la base** ne reprend pas les photos en échec. Pour réessayer, sélectionnez-les, faites un clic droit, puis **Analyse par l'IA › Contenu détaillé…**.

**Dans la fiche.** L'inventaire s'affiche sous la description, dans le champ **Éléments visibles**, une ligne par catégorie : « Corps : visage, mains, seins ». Le modèle et la date de l'analyse sont indiqués dessous. Vous pouvez le corriger : ajoutez, retirez ou renommez des éléments en gardant une ligne par catégorie et des virgules entre les éléments (une ligne sans « : » va dans « Autres »), puis cliquez sur **Enregistrer la fiche**. La mention « corrigé à la main » apparaît alors.

**Vos corrections sont protégées.** Une nouvelle analyse ne remplace pas un inventaire corrigé à la main, sauf si vous le demandez : dans la fenêtre **Analyse par l'IA**, cochez **Remplacer aussi ce qui a été corrigé à la main**. Si vous corrigez un inventaire pendant que le modèle l'analyse, votre correction l'emporte toujours. L'analyse ne change jamais la description.

## 5. Les métadonnées

L'onglet **Métadonnées** liste toutes les informations lues dans le fichier (EXIF, IPTC, XMP, GPS…), en trois colonnes : groupe, balise et valeur. Elles sont en lecture seule, car elles reflètent le contenu du fichier.

![Métadonnées triées et filtrées](images/metadonnees.png)

- **Trier** : cliquez sur l'en-tête **Groupe**, **Balise** ou **Valeur**. Un second clic inverse l'ordre (▲ croissant, ▼ décroissant). Les nombres sont triés dans l'ordre naturel (3, 20, 100).
- **Filtrer** : tapez un ou plusieurs mots dans le champ au-dessus du tableau. Seules les lignes qui contiennent tous ces mots (dans n'importe quelle colonne) restent affichées. La casse et les accents sont ignorés.
- **Un seul groupe** : choisissez-le dans la liste à droite du filtre (par exemple « GPS »).
- **Effacer le filtre** remet tout à zéro. Le compteur indique combien de balises sont affichées sur le total.

Le tri et le groupe choisis restent actifs quand vous passez d'une photo à l'autre.

## 6. Le lien avec Lightroom

Si vous utilisez Lightroom Classic, indiquez dans **Paramètres › Lightroom** le dossier qui contient vos catalogues `.lrcat`. À l'indexation suivante, chaque fiche indique les catalogues qui contiennent la photo.

Les catalogues sont lus **en lecture seule**. Si Lightroom est ouvert, PhotoDeepView lit une copie temporaire.

**Correspondance par le nom de fichier.** Un catalogue contient souvent les RAW, alors que le fichier indexé est un JPEG exporté. PhotoDeepView cherche donc :

1. le même fichier (même chemin) ;
2. sinon, le même nom de fichier sans l'extension. La casse et les suffixes d'export courants sont ignorés (`-Modifier`, `-Edit`, `-HDR`, `-2`, ` (1)`…). Ainsi, `_DSF1057.jpg` est relié à `_DSF1057.RAF`.

Comme un même nom peut revenir d'une année à l'autre, la date de prise de vue (à 2 secondes près) et l'appareil confirment le lien. La fiche affiche le degré de certitude :

| Niveau | Signification |
|---|---|
| **même fichier** | le chemin est identique |
| **certain** | même nom et même date de prise de vue |
| **probable** | même nom, mais une des deux dates est inconnue |

Si la date ou l'appareil diffère, aucun lien n'est créé.

**Catalogue créé sur l'autre système.** Si un catalogue a été fait sous Windows et que vous indexez sur Mac (ou l'inverse), déclarez la correspondance des disques dans **Paramètres › Lightroom**, une par ligne, par exemple `D:\Photos => /Volumes/Photos`.

## 7. Discuter avec le modèle (Chat)

L'onglet **Chat** permet de poser au modèle toutes sortes de questions sur une photo, par exemple : « Donne-moi une critique artistique de l'image IMG3456.jpg » ou « Dans quel pays a été prise cette photo ? ».

![Chat](images/chat.png)

- La photo concernée est celle sélectionnée dans la liste, ou celle dont vous citez le nom de fichier dans le message. Si plusieurs photos portent ce nom, choisissez la bonne dans la liste.
- La conversation peut continuer sur plusieurs messages : le modèle garde le fil.
- **Arrêter** interrompt une réponse en cours.

**Rien n'est enregistré sans votre accord.** Après chaque réponse, vous pouvez la corriger, lui donner un intitulé (par exemple « Critique artistique »), puis cliquer sur **Enregistrer dans la base**, ou sur **Ignorer**. Les réponses enregistrées apparaissent dans la fiche, avec le modèle utilisé, la date et votre message (le prompt). Elles sont trouvées par la recherche.

**Questions hors sujet.** Le modèle sait qu'il est l'assistant photo de PhotoDeepView. Il répond à tout ce qui touche la photo ou la photographie : contenu, lieu, pays, personnes, composition, lumière, technique, critique, titre, légende, mots-clés, retouche, histoire ou culture liées à l'image. Une question sans aucun rapport, comme « Quelle est la capitale de la Suisse ? » au sujet d'une photo de plage, reçoit une courte réponse marquée **hors sujet**. Cette réponse ne peut pas être enregistrée et ne reste pas dans la conversation. En cas de doute, le modèle répond normalement. Ce tri dépend du modèle : un petit modèle peut se tromper dans un sens ou dans l'autre.

## 8. Supprimer des photos de l'index

Sélectionnez une ou plusieurs photos dans la liste (Maj ou Cmd/Ctrl + clic), puis appuyez sur la touche **Suppr** ou faites un clic droit.

![Suppression](images/suppression.png)

Deux choix :

- **Supprimer** : les photos quittent la liste et vont dans la **corbeille** de la base. Elles reviendront aussi si vous réindexez leur dossier.
- **Supprimer et ne plus indexer** : même chose, et les fichiers sont ajoutés à la liste des exclusions. Ils seront ignorés lors des prochaines indexations.

**Les fichiers photo ne sont jamais supprimés du disque.** La suppression ne concerne que les fiches de la base, et elle se rattrape pendant 30 jours.

La liste des exclusions se consulte et se modifie dans **Paramètres › Exclusions** (section 10).

### La corbeille

Une photo supprimée de l'index n'est pas perdue tout de suite : **Fichier › Corbeille…** la garde avec **toute sa fiche** (description, corrections, inventaire, réponses du chat, mots-clés, visages nommés, séries, tirages et ventes, textes de publication, traductions) pendant **30 jours**, puis l'efface de la base. Le délai se règle dans la fenêtre (de 1 à 365 jours).

![La corbeille](images/corbeille.png)

- **Restaurer** remet les photos choisies telles qu'elles étaient, à leur place dans les séries. Si une photo a été indexée à nouveau entre-temps, son travail humain (corrections, noms, mots-clés…) est réappliqué sur la nouvelle fiche, et elle est retirée des exclusions.
- **Effacer définitivement…** et **Vider la corbeille…** effacent les fiches de la base, après confirmation. Une [sauvegarde du travail humain](#sauvegarde-du-travail-humain) peut encore les réappliquer si les photos sont indexées à nouveau.

Ni la mise à la corbeille ni l'effacement définitif ne touchent aux fichiers photo.

## 8 bis. Doublons et photos similaires

Menu **Fichier › Doublons et photos similaires…**. La fenêtre reste ouverte à côté de la fenêtre principale.

PhotoDeepView calcule pour chaque photo une **empreinte visuelle**, en local et sans IA : un résumé de l'image qui ne change presque pas quand la photo est redimensionnée, recompressée ou légèrement retouchée, et une mesure de **netteté**. L'empreinte est calculée pendant l'indexation, en quelques millisecondes par photo.

La fenêtre présente trois sortes de groupes :

- **Fichiers identiques** : le même fichier, octet pour octet, à plusieurs endroits.
- **Photos semblables** : la même image dans des fichiers différents (un export JPEG d'un RAW, une version réduite pour le web, une retouche légère).
- **Rafales** : des photos prises par le même appareil à moins de 3 secondes d'intervalle, presque identiques.

Dans chaque groupe, la photo **★ Suggérée** est en tête :

- pour des fichiers identiques, celle dont la fiche est la plus complète (modifiée à la main, puis décrite) ;
- sinon la plus nette ; à netteté presque égale (à 15 % près), la plus lourde, c'est-à-dire la meilleure définition.

Ce n'est qu'une suggestion. Pour chaque groupe :

- **Afficher dans la liste** montre les photos du groupe dans la fenêtre principale, pour les comparer et ouvrir leur fiche.
- **Retirer les autres de l'index…** garde la photo suggérée et retire les autres de la base, après confirmation. Elles sont ajoutées aux exclusions (section 8), pour ne pas revenir à la prochaine indexation.

**Des groupes resserrés.** Chaque groupe ne contient que des photos proches de la photo de référence du groupe, pas de simples voisines de voisines. Une rafale couvre au plus 30 secondes.

**Une fenêtre qui reste légère.** Seuls les groupes visibles à l'écran chargent leurs miniatures, et 40 photos au plus sont montrées par groupe. **Afficher dans la liste** les montre toutes dans la fenêtre principale.

**Groupes « Indexée plusieurs fois ».** Sous Windows et macOS, un même fichier peut avoir été indexé deux fois parce que son chemin était écrit avec des majuscules différentes (par exemple `D:\Photos` et `d:\photos`). Ce n'est pas une copie sur le disque : il n'y a qu'un seul fichier, avec deux fiches dans l'index. Pour ces groupes, **Retirer les autres de l'index…** n'ajoute pas d'exclusion, sinon le fichier lui-même serait exclu. Le bouton **Nettoyer les photos indexées plusieurs fois…** traite tous ces groupes d'un coup : les fiches en trop vont à la corbeille (elles restent restaurables), sans exclure le fichier, et la fiche la plus complète est gardée. Depuis la version 2.10.13, l'indexation ne crée plus de tels doublons.

Pour retrouver des photos qui se ressemblent sans être la même image (même lieu, même lumière, même ambiance), utilisez plutôt la [recherche par image](#3-ter-rechercher-par-image).

**Aucun fichier n'est jamais supprimé ni déplacé.** Pour supprimer vraiment un doublon du disque, faites-le vous-même dans le Finder, l'Explorateur ou Lightroom.

![Doublons et photos similaires](images/doublons.png)

**Photos indexées avant la version 0.6.1.** L'empreinte a été améliorée en 0.6.1 (elle distingue maintenant les ciels, les mers et les dégradés, que l'ancienne confondait) : les anciennes empreintes sont effacées à la mise à jour. Ces photos n'ont donc pas encore d'empreinte et ne sont pas comparées : la fenêtre indique leur nombre et propose **Calculer les empreintes manquantes**. Le calcul tourne en tâche de fond, sans IA, avec le bandeau habituel (Pause, Arrêter). Réindexer le dossier les calcule aussi.

## 8 ter. Personnes

Menu **Fichier › Personnes…**. Comme la fenêtre des doublons, elle reste ouverte à côté de la fenêtre principale.

**Tout se passe sur votre ordinateur.** Les visages sont trouvés et comparés par deux petits modèles livrés avec PhotoDeepView. Aucune image n'est envoyée à un serveur, pas même à votre modèle d'IA (LM Studio, Ollama). La recherche des visages se fait pendant l'indexation, en 0,1 à 0,3 seconde environ par visage. Les visages trop petits ou trop flous sont laissés de côté.

![Personnes](images/personnes.png)

La fenêtre a trois onglets :

- **Sans nom** : les visages qui se ressemblent sont regroupés. Cliquez sur **Nommer…** et tapez le nom de la personne. Si ce nom existe déjà, les visages s'ajoutent à cette personne. **Ignorer** écarte un groupe sans intérêt (passants, affiches). Un clic droit sur un visage permet de le nommer seul ou de l'ignorer, par exemple quand un visage s'est glissé dans le mauvais groupe.
- **À confirmer** : des visages sans nom qui ressemblent à une personne déjà nommée. Répondez **Oui** ou **Non**. Après un « Non », ce visage n'est plus proposé pour cette personne. Pour répondre en une fois, cochez plusieurs visages (case sous le visage, ou clic sur le visage ; **Tout cocher / décocher** les coche tous), puis cliquez **Oui pour les N cochée(s)** ou **Non pour les N cochée(s)**. Comme dans le Finder ou l'Explorateur, un clic sur un visage le sélectionne seul, **Maj+clic** sélectionne tous les visages entre le dernier cliqué et celui-ci, et **Cmd+clic** (Mac) ou **Ctrl+clic** (Windows) ajoute ou retire un visage. Le champ **Visages affichés** règle combien de visages sont montrés à la fois (de 20 à 1000, 60 par défaut) : plus il y en a, plus l'affichage est lent.
- **Personnes nommées** : chaque personne avec ses visages. **Afficher les photos** les montre dans la liste principale. **Renommer…** change le nom ; un nom déjà utilisé fusionne les deux personnes. **Oublier le nom…** rend ses visages anonymes. Un clic droit sur un visage puis **Ce n'est pas cette personne** corrige une erreur.

**Beaucoup de photos.** Pour former les groupes, chaque visage sans nom est comparé à tous les autres : avec des dizaines de milliers de visages, la première ouverture peut prendre une à plusieurs minutes. Le calcul utilise tous les cœurs du processeur et la fenêtre affiche son avancement en pourcentage. Les groupes sont ensuite gardés dans la base : aux ouvertures suivantes, seuls les nouveaux visages (photos indexées depuis, visages d'une personne oubliée) sont comparés, et l'affichage est rapide. **Oui**, **Non**, **Nommer…** et **Ignorer** répondent tout de suite, sans relancer la comparaison. Un visage nommé ou ignoré quitte simplement son groupe. Après avoir nommé beaucoup de visages, **Recalculer les groupes** refait la comparaison complète, pour redécouper des groupes qui ne tenaient qu'à ces visages.

**Auto-complétion des noms.** Quand vous nommez ou renommez, les personnes déjà connues sont proposées dès la première lettre : la liste se réduit à chaque lettre tapée, les personnes les plus souvent nommées en tête, avec leur nombre de visages. Le début du nom ou d'un de ses mots suffit (« el » propose Élodie Martin et Marc Eliot), sans tenir compte des accents ni des majuscules. Choisissez avec les flèches puis **Entrée**, ou cliquez ; **Entrée** valide ensuite. Sous la saisie, PhotoDeepView indique si le nom rejoint une personne existante ou crée une nouvelle personne, ce qui évite les doublons comme « Elodie » et « Élodie ».

![Auto-complétion du nom](images/nommer-autocompletion.png)

**Rien n'est jamais nommé sans vous.** PhotoDeepView propose, vous décidez. Les noms ne touchent ni les fichiers ni les catalogues Lightroom. Ils restent dans la base, même si une photo est réindexée.

**Chercher une personne.**

- Recherche classique : tapez son nom, ou une partie (« élo » trouve Élodie). Les accents et les majuscules ne comptent pas. Vous pouvez ajouter d'autres mots : « Élodie plage ».
- Recherche en langage naturel : « Élodie à la plage » cherche « à la plage » parmi les photos d'Élodie seulement. « Photos d'Élodie et Paul » montre les photos où ils apparaissent tous les deux.

La fiche d'une photo indique aussi les personnes reconnues (ligne **Personnes**).

**Photos indexées avant la version 0.5.** Leurs visages n'ont pas encore été cherchés. La fenêtre indique leur nombre et propose **Chercher les visages manquants**, qui tourne en tâche de fond avec le bandeau habituel (Pause, Arrêter).

L'option **Chercher les visages pendant l'indexation** se trouve dans **Paramètres › Modèle d'IA** (section 10). Elle est cochée par défaut.

> Les modèles de visages (SCRFD et ArcFace, du projet InsightFace) sont publiés pour un usage non commercial. Cela convient à une photothèque personnelle.

## 8 quater. Exporter

Menu **Fichier › Exporter**, ou clic droit dans la liste des photos. Quatre formats :

- **Planche-contact PDF…** : les vignettes en grille sur des pages A4, avec les attributs choisis sous chaque photo. Le **titre** est le premier champ de la fenêtre d'export. Il est prérempli avec le nom de la collection ou la recherche en cours : tapez simplement le vôtre. Vous choisissez aussi le nombre de photos par ligne (2 à 6) et l'affichage des **textes longs** (description, éléments visibles, réponses du chat) : **le début** (4 lignes, cases de même hauteur) ou **en entier** (par défaut ; les cases s'allongent et la planche continue sur les pages suivantes). Les vignettes sont recalculées depuis les fichiers, en tâche de fond (bandeau, bouton Arrêter). Une photo introuvable garde sa case avec « aperçu indisponible ».
- **Tableau CSV…** : une ligne par photo et une colonne par attribut choisi, dans l'ordre choisi. Le fichier s'ouvre directement dans Excel, Numbers ou LibreOffice : le séparateur suit les réglages régionaux de l'ordinateur (« ; » en français, « , » en anglais) et les accents sont conservés. Les intitulés des colonnes suivent la langue de l'interface.
- **Mini-site HTML…** : un dossier autonome à ouvrir dans n'importe quel navigateur, même sans Internet. Voir plus bas.
- **Copier les photos dans un dossier…** : copie les fichiers originaux dans le dossier choisi, par exemple pour les envoyer ou les retoucher. Les photos sont **copiées, jamais déplacées**. Un fichier qui existe déjà dans le dossier n'est **jamais remplacé** : la copie prend un autre nom, « (2) », « (3) »… La date de modification est conservée. En option, les fichiers annexes de même nom suivent la photo (`.xmp` de Lightroom, `.aae` d'Apple).

### Choisir les attributs

Pour la planche-contact, le CSV et le mini-site, la fenêtre d'export affiche la liste des **attributs à inclure**. Cochez ceux que vous voulez, puis réglez leur ordre avec **Monter** et **Descendre**. Votre choix est mémorisé et sert aux trois formats.

| Groupe | Attributs |
|---|---|
| Fichier | nom, dossier, chemin complet, date de prise de vue, taille |
| Prise de vue | appareil, objectif, ouverture, vitesse, ISO, focale, position GPS |
| Lightroom | catalogue, emplacement de la photo dans Lightroom, niveau de correspondance (même fichier, certain, probable) |
| IA | description, traductions de la description (voir [Traductions](#8-decies-traductions-des-descriptions)), sujet principal, mots-clés, éléments visibles, personnes, modèle d'IA |
| Chat IA | réponses du chat que vous avez enregistrées, avec le modèle et la date |
| Publication | légende, légende pour les réseaux, texte alternatif (ceux que vous avez enregistrés, voir [Textes de publication](#8-octies-textes-de-publication)) |
| Divers | rendu (couleur, noir et blanc…), nature de l'image (photo, illustration…), note en étoiles, collection, fiche modifiée à la main, tirages et ventes sans prix ni acheteur, prix et acheteurs des ventes (confidentiel) (voir [Tirages et ventes](#8-nonies-tirages-et-ventes)) |

Le menu **Préréglage** coche d'un coup une sélection courante : **Standard** (nom, date, personnes, description, mots-clés : le choix par défaut), **Minimal** (nom et date), **Complet** (tout sauf le chemin complet et les tirages et ventes) et **Lightroom** (nom, date, catalogue, emplacement, correspondance). Dès que vous modifiez la liste, le préréglage devient « Personnalisé ».

Un attribut vide pour une photo n'est **pas affiché** : une photo qui n'est dans aucun catalogue n'a pas de ligne Lightroom vide. Dans le CSV, la colonne reste, avec une case vide. La description n'imprime plus les lignes « Sujet principal » et « Mots-clés » : ce sont des attributs à part. Les mots-clés viennent de la description de l'IA ; à défaut, des mots-clés IPTC du fichier.

### Le mini-site HTML

Choisissez un dossier : PhotoDeepView y crée un **nouveau dossier** au nom du titre (« Été 2026 », sinon « Été 2026 (2) »… : rien n'est jamais écrasé). Ouvrez le fichier `index.html` qu'il contient :

- la page d'accueil montre les photos en grille, avec une **zone de recherche** : tapez quelques mots, les photos qui les contiennent tous restent affichées (accents et majuscules ignorés) ;
- un clic ouvre la **page de la photo** : l'image en grand (1600 px) et tous les attributs choisis, avec Précédente et Suivante. Si vous avez enregistré un **texte alternatif** pour la photo, il devient l'attribut `alt` de l'image (à défaut, le nom du fichier), ce qui aide les lecteurs d'écran ;
- le site fonctionne **hors ligne** et ne charge rien depuis Internet. Il suit le mode clair ou sombre du système.

Les originaux ne sont pas copiés : seulement des vignettes et des images réduites, dans les sous-dossiers `vignettes` et `images`. Vous pouvez envoyer le dossier entier (en ZIP par exemple) ou le copier sur une clé USB.

![Mini-site HTML](images/mini-site.png)

![Options d'export](images/export.png)

Avant chaque export, PhotoDeepView demande quelles photos exporter : **les photos sélectionnées** (Maj ou Cmd/Ctrl + clic) ou **toute la liste affichée** (le résultat de la recherche ou de la collection en cours). Puis vous choisissez le fichier ou le dossier de destination.

**L'export fonctionne pendant une indexation ou une analyse.** Il n'utilise pas le modèle d'IA : il s'affiche dans son propre bandeau vert, sous celui de l'indexation, avec sa barre de progression et son bouton **Arrêter**, et ne ralentit ni n'interrompt l'indexation. Un seul export à la fois. De même, les doublons, les personnes, les collections, la recherche et la fiche restent utilisables pendant l'indexation. Seules les autres tâches de fond (nouvelle description, analyse détaillée, calcul des empreintes ou des visages manquants) attendent la fin de celle en cours : un message l'indique dans la ligne d'état.

### Imprimer

**Fichier › Imprimer…** (Cmd+P / Ctrl+P) prépare la planche-contact PDF des photos sélectionnées ou de la liste affichée, puis l'ouvre dans le lecteur PDF du système. Choisissez l'imprimante et imprimez depuis ce lecteur. La fenêtre propose les mêmes options que l'export de la planche-contact (titre, photos par ligne, attributs, textes longs). Les PDF sont gardés 7 jours dans le dossier `impression` des données, puis supprimés.

## 8 quinquies. Séries et projets

Une **série** (ou un projet) rassemble des photos choisies par vous, dans l'ordre que vous voulez : une exposition, un livre, un reportage, une sélection pour un concours. Menu **Fichier › Séries et projets…**. La fenêtre reste ouverte à côté de la fenêtre principale.

**Mes séries.** La liste de vos séries, avec leur nombre de photos et leur note. **Afficher dans la liste** (ou un double-clic) montre la série dans la fenêtre principale, dans son ordre. **Renommer…**, une **note** libre (lieu d'exposition, format des tirages, date de remise) et **Supprimer la série…** : seule la série est supprimée, ses photos restent dans la base et sur le disque.

![Séries et projets](images/series.png)

**Ajouter des photos.** Sélectionnez-les dans la liste (Cmd/Ctrl ou Maj + clic pour en prendre plusieurs), puis clic droit › **Ajouter à une série…** : choisissez une série existante ou nommez-en une nouvelle. Une photo peut être dans plusieurs séries.

**Quand une série est affichée**, le clic droit propose aussi **Retirer de la série** (la photo reste dans la base), **Avancer dans la série** et **Reculer dans la série** pour changer l'ordre. Les exports (planche-contact, CSV, mini-site, copie) suivent l'ordre de la liste : c'est le moyen le plus simple de préparer les fichiers d'une exposition.

**Proposer un ordre d'accrochage.** Dans l'onglet **Mes séries**, **Proposer un ordre…** ouvre la fenêtre « Ordre de la série « nom » » (elle reste ouverte à côté de la fenêtre principale). Deux façons de procéder :

- **Demander à l'IA** envoie au modèle uniquement du texte : les descriptions (sans la ligne de mots-clés), les mots-clés, les dates et la note de la série, **pas les images**. La série ne peut pas dépasser 60 photos. Le modèle propose un ordre de commissaire d'exposition : ouverture forte, fil conducteur, transitions qui se répondent, rythme alternant plans larges et gros plans, deux images quasi identiques jamais côte à côte, fin. Il l'explique en 3 à 6 phrases, affichées sous les vignettes. La case **Consignes** (mémorisée) permet de le guider : commencer par…, finir sur…, alterner couleur et noir et blanc…
- **Transitions visuelles** est calculé sur l'ordinateur, sans IA : à partir de la photo actuellement en tête, chaque photo est suivie de la plus ressemblante parmi les restantes (couleurs, lumière, composition ; la même signature visuelle que la recherche par image).

L'ordre proposé s'affiche en vignettes numérotées. **Il n'est appliqué que si vous cliquez sur « Appliquer cet ordre »** ; **Rétablir l'ordre précédent** l'annule ensuite. Les exports suivent l'ordre de la série. Vos photos ne sont jamais modifiées.

![Ordre de la série](images/ordre-exposition.png)

**Séances proposées.** Le second onglet regroupe les photos prises lors d'une même sortie : photos du même jour sans long écart entre elles (2 heures par défaut), au même endroit si elles ont une position GPS (à moins de 3 km). Le nom proposé reprend la date, le nom du dossier s'il dit quelque chose, ou les personnes reconnues. Chaque proposition indique le nombre de photos, la durée, les heures, le lieu, les appareils et les personnes.

- **Créer la série…** en fait une série, après vous avoir laissé changer le nom ;
- **Afficher dans la liste** montre ses photos pour les regarder d'abord ;
- **Ignorer** la retire des propositions jusqu'à la fermeture de la fenêtre.

L'écart entre deux séances et le nombre minimal de photos se règlent en haut de l'onglet, puis **Recalculer**. Le calcul se fait sur l'ordinateur, sans IA et sans connexion. **Rien n'est créé sans vous**, et les photos déjà rangées dans une série ne sont plus proposées.

![Séances proposées](images/seances.png)

## 8 sexies. Mots-clés hiérarchiques

PhotoDeepView range tous les mots-clés de vos photos dans un **thésaurus** : une arborescence, par exemple *Lieux › Suisse › Lavaux*. Menu **Fichier › Mots-clés…**. La fenêtre reste ouverte à côté de la fenêtre principale.

**D'où viennent les mots-clés.**

- la ligne **Mots-clés** des descriptions de l'IA (ou de vos descriptions modifiées à la main) ;
- les mots-clés écrits dans les fichiers : IPTC, XMP, et la hiérarchie enregistrée par Lightroom (`lr:hierarchicalSubject`) ;
- sur demande, les **catalogues Lightroom** des photos : bouton **Lire les mots-clés de Lightroom**. Les catalogues sont seulement lus, jamais modifiés ; un catalogue ouvert dans Lightroom est lu à partir d'une copie.

Un mot-clé simple qui existe déjà dans l'arborescence la rejoint : si une photo porte *Lieux › Suisse › Lavaux* et qu'une description dit seulement « Lavaux », c'est le même mot-clé. Le thésaurus se met à jour tout seul après chaque indexation et quand vous modifiez une description.

![Mots-clés](images/mots-cles.png)

**La fenêtre.** Chaque mot-clé affiche son nombre de photos, sous-mots-clés compris ; le nombre entre parenthèses compte celles qui portent le mot-clé lui-même. La case du haut filtre la liste.

- **Afficher les photos** (ou un double-clic) : les photos du mot-clé et de ses sous-mots-clés ;
- **Renommer…** : toutes ses photos suivent ; si le nouveau nom existe déjà au même niveau, les deux sont fusionnés ;
- **Fusionner dans…** : réunit deux mots-clés (par exemple « chat » et « chats ») ;
- **Ranger sous…** : déplace un mot-clé, avec ses sous-mots-clés, sous un autre (ou à la racine, ou sous un mot-clé créé pour l'occasion) ;
- **Nouveau mot-clé…** : crée un mot-clé, rangé sous celui qui est sélectionné ;
- **Écarter…** : retire le mot-clé de toutes les photos ; ses sous-mots-clés remontent d'un niveau.

Pour ajouter un mot-clé à des photos, sélectionnez-les dans la liste, puis clic droit › **Ajouter un mot-clé…** : choisissez-en un dans le thésaurus ou tapez un nouveau nom. La fiche de chaque photo montre ses mots-clés avec leur chemin complet.

**Vos choix sont retenus.** Une description qui emploie un ancien nom rejoint le mot-clé renommé ou fusionné, et un mot-clé écarté ne revient pas à la mise à jour suivante. **Tout se passe dans la base** : vos fichiers, vos descriptions et vos catalogues Lightroom ne sont pas modifiés.

**Recherche.** La recherche par mots-clés tient compte de la hiérarchie : chercher « Lieux » trouve aussi les photos marquées *Lavaux*. Les exports (CSV, mini-site, planche-contact) utilisent les mots-clés du thésaurus.

## 8 septies. Disques externes et fichiers introuvables

Vos photos peuvent être sur un disque externe ou un partage réseau (NAS). Pour un photographe, une image inaccessible n'est pas forcément une image supprimée. PhotoDeepView distingue donc **quatre états** pour l'original de chaque photo :

| État | Signification |
|---|---|
| **Disponible** | L'original est à sa place. |
| **Disque hors ligne** | Le disque externe ou le partage réseau n'est pas branché. La photo reste dans la base : vous pouvez la chercher, lire sa fiche et voir sa vignette. |
| **Déplacée** | L'original a été retrouvé à un autre emplacement ; il reste à confirmer le nouveau chemin. |
| **Introuvable** | Le disque est là, mais l'original n'est plus à son chemin et n'a pas été retrouvé. |

Dans la liste, un repère **Disque hors ligne** ou **Introuvable** signale ces photos. L'état enregistré à la dernière vérification sert aussi de critère dans la [recherche avancée](#recherche-avancée) (choix **Fichier**).

**Fichiers vides ou abîmés.** Un fichier de 0 octet, ou dont le début ne contient que des zéros (copie interrompue, disque abîmé), ne contient plus d'image. L'indexation le signale une fois (« Fichier vide » ou « Fichier abîmé ») puis ne le relit plus tant que sa taille et sa date ne changent pas. PhotoDeepView ne le modifie jamais : si vous en avez une copie, remettez-la à sa place, elle sera indexée normalement.

**Consulter les photos débranchées.** Après chaque indexation, PhotoDeepView garde un aperçu de 1600 pixels des photos des disques externes, dans son dossier de données. La fiche et la visionneuse plein écran l'affichent quand le disque est débranché, avec un message qui le dit. Ce réglage se désactive dans la fenêtre **Vérifier les fichiers**.

**Fichier › Vérifier les fichiers…** fait le point sur toute la base et enregistre l'état de chaque photo : disponibles, disque hors ligne (par disque), déplacées et introuvables. Pour chaque groupe :

- **Afficher dans la liste** montre les photos concernées ;
- **Préparer la consultation hors ligne** calcule tout de suite les aperçus des photos d'un disque branché, avant de le débrancher. Quand l'option est active, les aperçus manquants se préparent seuls après chaque tâche s'il y en a peu (200 au plus) ; au-delà, PhotoDeepView demande d'abord : **Préparer maintenant**, **Plus tard** (redemandé au prochain démarrage) ou **Ne plus préparer** (décoche l'option) ;
- **Chercher dans les dossiers de photos** ou **Chercher dans un autre dossier…** retrouve les photos introuvables, en trois étapes, de la plus rapide à la plus sûre :
  1. **même nom, même taille, même date** de prise de vue (EXIF). Si plusieurs fichiers conviennent, leur contenu départage ;
  2. **même date et même image** : un fichier renommé ou réenregistré dont la signature visuelle est presque identique. Ces fichiers sont marqués « à vérifier » ;
  3. **contenu identique** : même taille et même empreinte SHA-256, quel que soit le nom.

  Les photos retrouvées passent à **Déplacée** et la liste des fichiers retrouvés s'affiche, avec l'étape qui les a trouvés (elle revient à la prochaine ouverture de la fenêtre tant que vous n'avez pas confirmé). Chaque ligne a une case : celles trouvées par l'image sont **décochées** au départ, vérifiez-les avant de les cocher. **Relier à leur nouvel emplacement…** met à jour les chemins des photos cochées, après confirmation ; elles redeviennent **Disponible**. Fiches, descriptions, mots-clés, visages et séries sont gardés ;
- **Emplacements des photos…** ouvre la table de correspondance des dossiers ([ci-dessous](#emplacements-des-photos)), plus rapide quand tout un dossier ou un disque a changé de chemin ;
- **Mettre les introuvables à la corbeille…** les retire de la liste, après confirmation. Leurs fiches restent restaurables pendant 30 jours ([La corbeille](#la-corbeille)).

![Vérifier les fichiers](images/verifier-fichiers.png)

**Aucun fichier n'est déplacé, renommé ni supprimé** : seuls les chemins enregistrés dans la base changent, et seulement si vous le confirmez.

### Emplacements des photos

Quand un dossier entier change de place (nouveau disque, NAS renommé, photos passées du Mac au PC), inutile de chercher les fichiers un par un : **Fichier › Sauvegarde et transfert › Emplacements des photos…** (ou le bouton du même nom dans **Vérifier les fichiers**) ouvre une **table de correspondance**.

![Emplacements des photos](images/emplacements.png)

- Chaque ligne associe un **dossier d'origine** (tel qu'il est enregistré dans la base, avec son nombre de photos) à un **dossier sur cet ordinateur** (bouton **Choisir…**). Par exemple `/Volumes/Photos` → `D:\Photos`, ou `\\NAS\Archives` → `/Volumes/Archives`. Les séparateurs `/` et `\` sont adaptés. PhotoDeepView propose le dossier quand il le reconnaît (même nom de dossier sur un disque branché, ou correspondance déjà utilisée).
- **Aperçu** vérifie, **sans rien modifier**, ce que donnera le changement : pour chaque ligne, le nombre de photos **retrouvées** et **introuvables** au nouvel emplacement, les **conflits** (le nouveau chemin est déjà dans la base pour une autre photo) et les **catalogues Lightroom** retrouvés. La fenêtre indique aussi les photos qui resteront introuvables faute de correspondance, et dans quels dossiers.
- Les dossiers sur d'autres ordinateurs du réseau (`\\serveur\…`) ne sont pas vérifiés, sauf si vous cochez la case prévue : Windows enverrait l'identité de votre session à ces ordinateurs.
- **Appliquer** fait d'abord une **copie de la base** à côté d'elle (`….avant-emplacements-AAAAMMJJ-HHMMSS.bak`), puis met à jour les chemins des photos et des dossiers à indexer. Les photos retrouvées redeviennent **Disponible** ; un chemin en conflit est laissé tel quel. Fiches, descriptions, visages, séries et mots-clés sont gardés, et aucun fichier n'est touché.

Les correspondances appliquées sont retenues et proposées la fois suivante, ici comme à l'import d'une archive.

## 8 octies. Textes de publication

Pour une exposition, un site, un livre ou Instagram, il faut des textes : une légende, un texte pour les réseaux, un texte alternatif pour les personnes malvoyantes. PhotoDeepView les fait rédiger par le modèle de vision local (le même serveur que pour les descriptions) et vous les laisse relire. Sélectionnez une ou plusieurs photos, puis clic droit › **Textes de publication…**. La fenêtre reste ouverte à côté de la fenêtre principale.

![Textes de publication](images/textes-publication.png)

**Les trois textes.**

- **Légende** : une ou deux phrases pour un site, un livre ou un cartel d'exposition, sans mot-dièse ;
- **Légende pour les réseaux** : style Instagram, 2 à 4 phrases puis 5 à 10 mots-dièse. Un compteur indique la longueur, jusqu'à 2 200 caractères ;
- **Texte alternatif** : ce que montre l'image, pour les personnes malvoyantes (attribut alt d'une page web). 250 caractères au plus, sans mot-dièse ni « photo de ».

Le modèle voit l'image, mais aussi la description, les mots-clés, les personnes reconnues, la date et le lieu (ville et pays IPTC) de la photo.

**Les réglages de la fenêtre.**

- **Langue des textes** : français, English, Deutsch, Español, Italiano, Português ou Nederlands. Par défaut, la langue des descriptions ; votre choix est mémorisé ;
- **Consignes** : une zone libre pour le modèle (ton, exposition à citer, mots-dièse à inclure…). Elle est aussi mémorisée.

**Rédiger et enregistrer.**

- **Rédiger avec l'IA** écrit les trois textes de la photo affichée ; **Rédiger pour les N photos** s'applique à toute la sélection, en sautant les photos dont les textes sont déjà rédigés ou modifiés. **Arrêter** interrompt la rédaction ;
- vous pouvez corriger chaque texte à la main ; **Copier**, à côté de chacun, le place dans le presse-papiers ;
- les flèches **◀ ▶** passent d'une photo à l'autre ;
- **Enregistrer** garde les textes de la photo affichée, **Enregistrer les N photos** ceux de toute la sélection. **Rien n'est enregistré avant ce clic**, et **rien n'est écrit dans vos fichiers photo** : les textes sont conservés dans la base, par langue. Vider un texte puis enregistrer le supprime.

Si le fichier de la photo est hors ligne ou introuvable, le modèle ne peut pas rédiger : il a besoin de l'image.

**Les exports.** Les textes enregistrés forment le groupe d'attributs **Publication** (Légende, Légende pour les réseaux, Texte alternatif) du CSV, du mini-site HTML et de la planche-contact PDF, dans la langue de l'interface lorsqu'ils existent dans cette langue. Le mini-site s'en sert aussi comme texte alternatif des images.

**Dans la fiche.** La fiche de chaque photo a aussi une section **Textes de publication**, sous les éléments visibles : les trois textes enregistrés dans la langue choisie, modifiables, avec un bouton **Copier** pour chacun. **Rédiger avec l'IA** les fait proposer par le modèle pour la photo affichée ; ils ne sont enregistrés qu'avec **Enregistrer la fiche**. **Plus d'options…** ouvre la fenêtre complète (langue, consignes, plusieurs photos).

## 8 nonies. Tirages et ventes

Pour garder la trace de vos tirages et de vos ventes (format, papier, numéro dans une édition limitée, prix, acheteur, galerie ou exposition), la fiche de chaque photo a une section **Tirages et ventes** qui liste ses lignes, avec un bouton **Gérer…**. La fenêtre s'ouvre aussi par clic droit sur une photo › **Tirages et ventes…**.

![Tirages et ventes d'une photo](images/tirages-ventes.png)

La fenêtre liste les lignes de la photo ; le formulaire permet d'en ajouter ou d'en corriger :

- **Type** : Tirage ou Vente ; **Date** (format 2025-03-14) ; **Quantité** ;
- **Format** (les formats déjà utilisés sont proposés en saisie semi-automatique) et **Papier ou support** ;
- **Édition limitée** : numéro / taille, facultatif ;
- **Prix total** et **devise** ; **Acheteur** ; **Lieu ou occasion** ; **Note**.

Boutons : **Ajouter** (ou **Enregistrer les modifications** pour une ligne sélectionnée), **Nouvelle ligne** (vide le formulaire) et **Supprimer…**, qui demande confirmation.

**Avertissements.** La fiche affiche un ⚠ quand un numéro d'édition est vendu deux fois, quand un numéro dépasse la taille de l'édition, ou quand l'édition est épuisée.

**Vos données restent chez vous.** Tout est gardé dans la base, sur votre ordinateur, noms des clients compris ; rien n'est envoyé nulle part et rien n'est écrit dans les fichiers photo.

**Le récapitulatif.** **Fichier › Tirages et ventes…** ouvre la synthèse de toute la base :

![Récapitulatif des tirages et ventes](images/ventes.png)

- les **totaux** : nombre de tirages, de ventes, de photos vendues, chiffre d'affaires par devise, et le détail par année ;
- une zone **Filtrer** (nom de fichier, lieu, acheteur, format…) ;
- **Afficher toutes les photos tirées ou vendues** montre ces photos dans la fenêtre principale ; **Afficher la photo** affiche celle de la ligne sélectionnée.

**Export.** L'attribut **Tirages et ventes** (groupe Divers) exporte les lignes **sans prix ni acheteur**. Les prix et les noms des acheteurs ne sortent que si vous cochez exprès l'attribut **Prix et acheteurs des ventes (confidentiel)**. Le préréglage **Complet** ne coche aucun des deux.

## 8 decies. Traductions des descriptions

Les descriptions sont rédigées dans une langue ; vous pouvez en garder des traductions (français, English, Deutsch, Español, Italiano, Português, Nederlands) sans toucher à la description d'origine, qui ne change jamais.

**Dans la fiche.** Sous la description, la ligne **Traduction :** permet de choisir une langue. **Traduire avec l'IA** envoie le **texte de la description seulement** (aucune image) au serveur de vision configuré. La traduction proposée est modifiable ; elle n'est enregistrée qu'avec **Enregistrer la fiche**. Une ligne d'information indique quel modèle l'a traduite, si elle a été corrigée à la main, et si elle est **périmée** (la description d'origine a changé depuis : traduisez-la à nouveau si besoin).

**Traduire toute la base.** **Fichier › Traduire les descriptions…** :

![Traduire les descriptions](images/traduire.png)

- choisissez la **langue** et la portée : **Toute la base** ou **Les photos affichées dans la liste** ;
- la case **Retraduire aussi les traductions corrigées à la main** est décochée par défaut : une traduction corrigée à la main est marquée et protégée ;
- la fenêtre indique le nombre de descriptions à traduire ; les photos dont la traduction est à jour sont passées ;
- la traduction tourne en tâche de fond : **Pause** et **Arrêter** dans la fenêtre principale. Les traductions déjà faites sont enregistrées.

**Recherche et export.** La recherche trouve aussi les mots des traductions. L'attribut **Traductions de la description** (groupe IA) est disponible dans les exports PDF, CSV et HTML.

## 9. Les bases d'indexation

Toutes vos photothèques peuvent tenir dans une seule base. Vous pouvez aussi en créer plusieurs, par exemple une par disque ou par projet. Le menu **Fichier** propose :

- **Nouvelle base…** (Cmd/Ctrl + N) : crée une base vide à l'endroit choisi ;
- **Ouvrir une base…** (Cmd/Ctrl + O) : ouvre une base existante ;
- **Bases récentes** : rouvre rapidement une base utilisée récemment.

La base ouverte est rappelée dans la ligne d'état et dans les paramètres. PhotoDeepView refuse d'ouvrir un fichier SQLite qui n'est pas une de ses bases, pour ne jamais l'abîmer.

**Copie de sécurité automatique.** Quand une nouvelle version du logiciel doit faire évoluer la structure d'une base, elle en fait d'abord une copie à côté d'elle, par exemple `photodeepview.db.v5.bak`. Une copie existante n'est jamais écrasée. Si quelque chose se passait mal, il suffit d'ouvrir cette copie (après l'avoir renommée en `.db`).

### Sauvegarder et transférer la base

Le menu **Fichier › Sauvegarde et transfert** permet de garder une copie de la base, de la passer d'un Mac à un PC (ou l'inverse) ou de la confier à quelqu'un.

**Exporter une archive de la base…** enregistre un fichier `.pdvarchive` : une copie complète et cohérente de la base (descriptions, fiches modifiées, analyses, chat, personnes, séries, collections), et une description des dossiers où se trouvent les photos. Les **photos elles-mêmes ne sont pas dans l'archive** : copiez-les à part (disque externe, NAS…). Une archive existante n'est jamais écrasée. L'export fonctionne pendant une indexation.

**Importer une archive…** ouvre une fenêtre qui montre ce que contient l'archive (nombre de photos, date, système d'origine) et ses **dossiers racine**, par exemple `/Users/michel/Pictures`. Pour chacun, indiquez où se trouvent ces photos sur cet ordinateur (bouton **Choisir…**), par exemple `D:\Photos` sur Windows. Tous les chemins sont adaptés, séparateurs compris (`/` sur Mac, `\` sur Windows) ; un champ laissé vide garde les chemins tels quels. Le bouton **Aperçu** montre, avant l'import, combien de photos et de catalogues Lightroom seront retrouvés avec ces dossiers, et lesquels resteront introuvables (voir [Emplacements des photos](#emplacements-des-photos)). Choisissez ensuite :

- **Remplacer la base ouverte** : elle est d'abord **sauvegardée** à côté d'elle (`….avant-import-AAAAMMJJ-HHMMSS.bak`), puis remplacée ;
- **Créer une nouvelle base** : vous choisissez le fichier, qui ne doit pas déjà exister.

Si les dossiers racine de l'archive se trouvent sur d'autres ordinateurs du réseau (chemins Windows de la forme `\\serveur\partage\…`), la fenêtre affiche une case **Autoriser les dossiers sur d'autres ordinateurs du réseau**. Sans elle, ces chemins ne sont jamais contactés (Windows enverrait l'identité de votre session à ces ordinateurs) et l'import est refusé avec un message ; indiquer un dossier local pour ce dossier racine fonctionne aussi. Une archive qui contient des règles inconnues dans sa base ou des empreintes de photo invalides est refusée sans rien changer : n'importez que des archives que vous avez faites vous-même ou reçues d'une personne de confiance. L'espace libre sur le disque est vérifié avant l'extraction.

La base importée s'ouvre ensuite. La ligne d'état indique combien de chemins ont été adaptés et combien de fichiers ne sont pas trouvés à leur nouvel emplacement : dans ce cas, vérifiez les dossiers indiqués. Les photos ne sont jamais copiées, déplacées ni modifiées. Une archive créée par une version plus récente de PhotoDeepView est refusée, sans rien changer.

![Importer une archive](images/import-archive.png)

Pour revenir en arrière après un import, ouvrez la copie `.bak` (Fichier › Ouvrir une base…, après l'avoir renommée en `.db`).

### Partager une archive anonymisée et chiffrée

Pour confier votre travail à quelqu'un (un éditeur, un graphiste, un autre photographe, l'assistance) sans livrer votre vie privée, **Fichier › Sauvegarde et transfert › Exporter une archive à partager…** prépare une archive `.pdvarchive` adaptée.

![Archive à partager](images/archive-partage.png)

- **Photos** : toute la base, les photos affichées (le résultat d'une recherche ou d'une [requête de filtres](#langage-de-filtres)) ou les photos sélectionnées. Les autres photos, et les personnes qui n'apparaissent sur aucune photo partagée, ne sont pas dans l'archive.
- **Anonymiser** (coché par défaut), sur une **copie** de la base :
  - les **noms des personnes** deviennent « Personne 1 », « Personne 2 »… partout : visages, descriptions, analyses, réponses du chat gardées, textes de publication, traductions, mots-clés, séries, requêtes enregistrées ;
  - les **empreintes et images des visages** sont retirées (les cadres et les pseudonymes restent) ;
  - les **coordonnées GPS** et les **lieux** des métadonnées (ville, région, pays) sont retirés ;
  - les **numéros de série** du boîtier et de l'objectif, le **propriétaire** de l'appareil, l'**auteur**, le **copyright** et les coordonnées de contact sont retirés des métadonnées ;
  - les **acheteurs**, lieux et notes des tirages et ventes sont retirés (formats, éditions et prix restent) ;
  - les **chemins** : dossiers racine masqués (« /PhotoDeepView/Dossier 1/2024/IMG_0001.jpg », choix par défaut), ou plus aucun nom de dossier ni de fichier d'origine (« photo-000123.jpg »), ou gardés tels quels. Les catalogues Lightroom deviennent « Catalogue 1 ».

  Sont toujours retirés d'une archive à partager : la corbeille, les dossiers exclus, les adresses de vos serveurs d'IA et les mesures de vitesse. La copie est ensuite **compactée** : les données retirées ne restent pas cachées dans le fichier.
- **Aperçus** (1024 px par défaut ; 512 px, 1600 px ou aucun) : une image de chaque photo, réencodée **sans aucune métadonnée** (ni GPS, ni numéro de série). Celui qui importe l'archive voit les photos dans la liste, la fiche et la visionneuse, sans les fichiers d'origine.
- **Chiffrer avec un mot de passe** (coché par défaut) : l'archive est chiffrée en **AES-256** (mode GCM, clé tirée du mot de passe par PBKDF2-SHA-256, 600 000 itérations). Au moins 8 caractères ; une archive modifiée, tronquée ou ouverte avec un mauvais mot de passe est refusée. **Sans le mot de passe, l'archive ne peut pas être ouverte**, et il n'existe aucun moyen de le retrouver. Transmettez-le par un autre moyen que l'archive (téléphone, message séparé).

La base ouverte n'est **jamais modifiée**. Les descriptions peuvent encore citer des lieux (« devant la cathédrale de Lausanne ») ou des détails écrits en toutes lettres : relisez-les avant de partager si c'est important.

**Ouvrir une archive à partager** : **Importer une archive…** comme d'habitude. Si elle est chiffrée, PhotoDeepView demande le mot de passe. La fenêtre d'import indique si l'archive est anonymisée et combien d'aperçus elle contient. Après l'import, les aperçus sont rangés avec les aperçus de consultation hors ligne : les photos s'affichent même si leurs fichiers ne sont pas sur cet ordinateur. Comme toute archive reçue, elle est vérifiée avant l'import (règles inconnues, empreintes invalides, noms d'aperçus piégés, fichiers qui ne sont pas des JPEG : refusés).

### Sauvegarde du travail humain

**Le principe.** PhotoDeepView peut reconstruire sa base à partir des originaux, mais ne doit jamais dépendre de l'IA pour préserver votre travail. Tout ce que vous avez fait vous-même est donc sauvegardé à part, dans un fichier lisible, et peut être réappliqué indépendamment d'une réindexation :

![Sauvegarde du travail humain](images/travail-humain.png)

- les **noms des personnes** (et les visages écartés) ;
- les **fiches corrigées** à la main (description, date, appareil, lieu, rendu couleur) et les **inventaires corrigés** ;
- les **réponses du chat** que vous avez gardées ;
- les **séries** (avec leur ordre et leur note), les **mots-clés** ajoutés à la main et le **rangement du thésaurus** (mots-clés créés, renommés, fusionnés ou écartés) ;
- les **tirages et ventes**, les **textes de publication** et les **traductions corrigées** ;
- les **collections** et la liste des **exclusions**.

Les descriptions de l'IA n'y sont pas : elles se refont.

**Sauvegarde automatique.** Elle est activée par défaut : à l'ouverture d'une base, toutes les heures et à la fermeture de l'application, PhotoDeepView écrit le fichier du jour `travail-humain-AAAA-MM-JJ.json`, **seulement si quelque chose a changé**. Les 30 derniers jours sont gardés. Le dossier par défaut est à côté de la base (`<nom de la base>-travail-humain`). Choisissez-en un autre, par exemple un dossier synchronisé avec votre cloud ou un disque de sauvegarde, dans **Fichier › Sauvegarde et transfert › Travail humain…**.

**Chaque photo est reconnue par son contenu**, l'empreinte SHA-256 de son fichier, et non par son chemin. La sauvegarde se réapplique donc sur une base reconstruite de zéro, sur un autre disque ou un autre ordinateur (Mac ou Windows). Si l'empreinte a changé (fichier retouché), la photo est reconnue par son chemin, puis par son nom de fichier et sa taille.

**Réapplication.** Dans la même fenêtre, **Réappliquer la sauvegarde choisie…** (ou **Réappliquer un fichier…**) montre d'abord un **aperçu**, sans rien écrire : nombre de photos retrouvées (par empreinte, par chemin, par nom et taille), photos non retrouvées (avec leurs chemins), fiches déjà corrigées autrement dans la base (**conflits**), personnes, séries, collections et mots-clés. **Réappliquer** complète ensuite la base :

- rien n'est effacé, et réappliquer deux fois ne crée pas de doublons ;
- une fiche que vous avez déjà corrigée dans la base n'est pas remplacée, sauf si vous cochez **En cas de conflit, remplacer la fiche de la base par celle du fichier** ;
- si les visages d'une photo n'ont pas encore été cherchés, les noms attendent et sont posés automatiquement lors de la recherche des visages ;
- une sauvegarde du travail humain actuel est faite juste avant.

**Exporter vers un fichier…** enregistre le travail humain où vous voulez, par exemple pour l'envoyer sur un autre ordinateur.

### Statistiques de la base

**Fichier › Statistiques…** résume la base ouverte, sans rien modifier :

- les chiffres clés : nombre de photos, taille totale des fichiers, période de prise de vue, photos décrites par l'IA, échecs, fiches modifiées à la main, contenu analysé en détail, photos avec position GPS, photos présentes dans un catalogue Lightroom, réponses du chat, visages et personnes nommées, fichiers exclus ;
- des répartitions en barres : par année de prise de vue, par appareil, par dossier, par format, par rendu (couleur, noir et blanc, viré) et par modèle d'IA ayant écrit les descriptions. Les listes les plus longues gardent les 11 premières lignes, le reste est regroupé dans « Autres ».

![Statistiques](images/statistiques.png)

## 9 bis. Performances des modèles

**Fichier › Performances des modèles…** compare la durée des réponses de chaque modèle sur chaque serveur. Les mesures sont prises pendant l'indexation (description) et l'analyse détaillée, sans rien faire de plus.

**Mesures par modèle et par serveur.** Choisissez la période : Toutes les mesures, 30 derniers jours, 7 derniers jours ou Dernières 24 heures. Le tableau donne, par serveur, modèle et tâche (Description, Analyse détaillée, Test de vitesse) :

- Réponses et Échecs ;
- Moyenne (s), Médiane (s), Plus rapide (s) et Plus lente (s) ;
- Images/min : la vitesse d'un serveur qui traite une photo à la fois ;
- Dernière mesure.

Le modèle le plus rapide de chaque tâche est en gras. La durée de préparation de l'image n'est pas comptée.

**Test de vitesse.** Cochez les serveurs à comparer : ils décrivent les mêmes photos, l'un après l'autre. Choisissez des photos tirées au hasard (nombre de 1 à 50, 5 par défaut) ou « Utiliser les N photo(s) sélectionnées », puis cliquez sur **Lancer le test**. Seules les durées sont enregistrées : les descriptions ne le sont jamais et les fiches ne changent pas. Évitez de lancer une indexation en même temps : les mesures seraient faussées.

**Effacer les mesures** remet les compteurs à zéro. Le bouton demande un second clic : « Confirmer l'effacement de toutes les mesures ».

## 10. Paramètres

Ouvrez **Fichier › Paramètres…** (Cmd/Ctrl + ,). Les réglages sont répartis en six onglets. Cliquez sur **Enregistrer** pour les appliquer.

![Paramètres](images/parametres.png)

**Modèle d'IA**
- **Type de serveur** : Ollama, compatible OpenAI (LM Studio, llama.cpp, vLLM…) ou « Intégré à PhotoDeepView » (section 1 bis). Avec le modèle intégré, il n'y a ni adresse ni clé : le bouton **Modèles intégrés…** ouvre la fenêtre des modèles.

  ![Paramètres avec le modèle intégré](images/parametres-modele-integre.png)

- **Adresse du serveur**, et **clé d'API** si votre serveur en demande une.
- **Modèle** : choisissez-le dans la liste des modèles installés sur le serveur (ou sur cet ordinateur pour le modèle intégré). Après avoir changé d'adresse, cliquez sur **Actualiser la liste**. Un message indique si la connexion a réussi.
- **Langue des descriptions** : la langue dans laquelle le modèle écrit les descriptions. Au premier lancement, c'est la langue de l'interface. Les descriptions déjà écrites ne sont pas traduites : pour les refaire dans la nouvelle langue, utilisez **Analyse par l'IA › Description…** (section 4). La recherche en langage naturel avec bge-m3 comprend les deux langues : une question en anglais trouve aussi des photos décrites en français.
- **Serveurs d'IA supplémentaires (traitement en parallèle)** : si un autre ordinateur du réseau local fait tourner Ollama ou LM Studio, ajoutez-le avec **Ajouter un serveur…**.
  - Indiquez son type, son adresse (par exemple `http://192.168.1.30:1234` pour LM Studio, `:11434` pour Ollama) et sa clé d'API s'il en demande une.
  - Cliquez sur **Tester** : la liste de ses modèles se remplit. Choisissez le même modèle que le serveur principal, ou un modèle vision équivalent.
  - Pendant l'indexation, l'analyse détaillée et les nouvelles descriptions, les photos se répartissent entre tous les serveurs activés, une à la fois chacun. Avec deux serveurs de même puissance, le traitement va environ deux fois plus vite. Le bandeau indique le nombre de serveurs.
  - Un serveur en panne ne bloque pas les autres : ils continuent, et reprennent la photo qu'il attendait de traiter quand il n'y a plus rien d'autre à distribuer. Seule une erreur propre à une photo (image illisible, modèle trop lent pour elle) la compte en échec.
  - La recherche et le chat utilisent toujours le serveur principal. La langue, les prompts et la taille d'image sont les mêmes pour tous.
  - Des serveurs supplémentaires peuvent accompagner un modèle principal intégré. Le modèle intégré, lui, ne peut pas être un serveur supplémentaire.
  - Décochez **Activé** pour mettre un serveur de côté sans le supprimer.
- **Taille de l'image envoyée au modèle** : côté long en pixels, 1536 par défaut, de 512 à 4096. Elle sert pour la description, le chat, l'analyse détaillée et la vérification des résultats en regardant les images. Plus grand donne plus de détails au modèle, mais prend plus de temps et de mémoire. Ce réglage peut aussi être choisi à côté du bouton d'indexation (**Image envoyée :**).
- **Cœurs utilisés par la passe rapide** : nombre de photos traitées en même temps sans IA, la moitié des cœurs par défaut, de 1 au nombre de cœurs de l'ordinateur. Le nouveau nombre s'applique à la prochaine indexation lancée, pas à celle en cours.
- **Analyser le contenu en détail pendant l'indexation** : après la description, le modèle fait l'inventaire des éléments visibles des photos qui n'en ont pas encore (section 4 bis). Désactivée par défaut, car l'indexation prend alors environ deux fois plus de temps.
- **Chercher les visages pendant l'indexation (Personnes)** : cochée par défaut. Les visages sont cherchés sur votre ordinateur, sans le modèle d'IA (section 8 ter).
- **Empêcher la mise en veille de l'ordinateur pendant l'indexation et les autres tâches** : coché par défaut. L'écran peut s'éteindre, mais l'ordinateur reste actif jusqu'à la fin de la tâche. Sur un Mac portable, laissez l'écran ouvert.
- **Attente maximale d'un serveur d'IA injoignable (minutes)** : durée pendant laquelle PhotoDeepView attend un serveur qui ne répond plus (30 minutes par défaut) ; au-delà, l'indexation s'arrête proprement et les photos restantes seront traitées à la prochaine.

**Prompts**

![Paramètres › Prompts](images/parametres-prompts.png)

- **Prompt de description automatique** : la consigne envoyée au modèle pour décrire chaque photo pendant l'indexation. Modifiez-la librement : style, longueur, points à décrire…
  - La recherche a besoin du cadrage et de la ligne « Mots-clés : ». Si votre texte ne les demande pas, PhotoDeepView les ajoute à la fin.
  - Le prompt réellement envoyé est enregistré dans la fiche de chaque photo.
  - Le nouveau prompt s'applique aux photos décrites ensuite. Pour l'appliquer à des photos déjà décrites, utilisez **Analyse par l'IA › Description…** (section 4).
  - Tant que vous ne l'avez pas modifié, le prompt par défaut suit la **langue des descriptions**.
- **Consigne de l'analyse détaillée (éléments visibles)** : la consigne envoyée au modèle pour faire l'inventaire des éléments visibles (section 4 bis). Vous pouvez réécrire le contexte ou le vocabulaire.
  - PhotoDeepView ajoute toujours, après votre texte, le format de réponse (JSON avec les catégories fixes, 12 éléments au plus par catégorie) : vos changements ne peuvent pas empêcher de lire les réponses.
  - Le prompt complet envoyé est enregistré avec chaque analyse.
  - Pour l'appliquer à des photos déjà analysées, sélectionnez-les puis clic droit › **Analyse par l'IA › Contenu détaillé…**.
- **Prompt du chat** : le rôle du modèle dans le chat et les sujets qu'il accepte. La règle qui signale les questions hors sujet (section 7) est toujours ajoutée, même si vous modifiez ce texte.
- **Rétablir le prompt par défaut** : un clic remet le texte d'origine. Cliquez ensuite sur **Enregistrer**.

**Recherche**
- Le serveur et le **modèle d'embeddings** de la recherche en langage naturel, avec les boutons **Actualiser la liste** et **Tester** (voir la section 3).
- **Comprendre la demande avec le modèle d'IA** : activé par défaut (voir la section 3).
- **Affiner le classement avec le modèle d'IA** : option plus précise et plus lente (voir la section 3).
- **Vérifier les meilleurs résultats en regardant les images** : option la plus fiable et la plus lente (voir la section 3).

**Interface**
- **Langue de l'interface** : **Langue du système** (par défaut : français si votre ordinateur est en français, sinon anglais), **Français** ou **English**. Le changement s'applique au prochain démarrage de PhotoDeepView. Les intitulés des exports (planche-contact, CSV, mini-site) suivent aussi cette langue.
- **Afficher une vignette à côté du nom de fichier**, et **taille des vignettes**.
- **Dossier des données** et **base d'indexation ouverte**, pour information.

**Lightroom**
- **Dossier des catalogues (.lrcat)**, facultatif.
- **Correspondances de disques** entre Windows et Mac (voir la section 6).

**Exclusions**
- La liste des fichiers à ne plus indexer dans la base ouverte.
- **Retirer de la liste** : le fichier sera de nouveau indexé à la prochaine indexation.
- **Ajouter des fichiers…** : exclut des fichiers sans passer par la liste principale.

*Règles d'indexation (depuis la 2.11.0).* Cet onglet règle aussi les fichiers que l'indexation ignore d'elle-même. Les règles sont actives par défaut et vous avez le dernier mot :
- **Dossiers ignorés** : une liste de noms de dossiers, un par ligne, sans tenir compte des majuscules. Un dossier de ce nom est ignoré avec tout son contenu. Liste par défaut : node_modules, bower_components, .git, .svn, .hg, __pycache__, site-packages, .venv, venv, Program Files, Program Files (x86), ProgramData, Windows, AppData, $RECYCLE.BIN, System Volume Information, .Trash, .Trashes, .cache, Caches. Le bouton **Remettre la liste par défaut** la rétablit.
- **Ignorer les dossiers de logiciels (qui contiennent un .exe, une .dll…) et les paquets .app** : un dossier qui contient des fichiers .exe, .dll, .so, .dylib, .jar, .msi ou .sys est ignoré avec ses sous-dossiers, car ses images sont des icônes, des boutons ou des fonds d'interface.
- **Ignorer les images de moins de … pixels** : la valeur porte sur le côté le plus long (300 par défaut, 0 pour ne rien écarter). Les fichiers RAW ne sont jamais écartés pour leur taille, et une image dont la taille est inconnue est gardée.
- Le dossier de photos que vous choisissez n'est jamais ignoré lui-même, seulement ses sous-dossiers. La surveillance des dossiers suit les mêmes règles. À la fin de l'indexation, la ligne d'état indique combien d'images ont été écartées parce qu'elles étaient trop petites.
- **Après l'enregistrement, chercher les photos déjà indexées que ces règles écartent (proposées pour la corbeille)** : après l'enregistrement des paramètres, PhotoDeepView les compte et demande confirmation avant de les mettre dans la corbeille de PhotoDeepView. Elles quittent la liste et se restaurent pendant le délai de la corbeille ; les fichiers ne sont jamais touchés.

## 11. Formats pris en charge

| Type | Extensions |
|---|---|
| Images courantes | JPEG, PNG, WebP |
| HEIC et TIFF | `.heic`, `.heif`, `.tif`, `.tiff` |
| RAW | `.dng`, `.cr2`, `.cr3`, `.nef`, `.arw`, `.raf`, `.orf`, `.rw2`, `.pef`, `.srw` |

Pour les RAW, PhotoDeepView utilise l'aperçu JPEG que l'appareil enregistre dans le fichier : c'est rapide et fidèle au rendu de l'appareil. S'il n'y en a pas, le RAW est développé. Avant l'envoi au modèle, les images sont remises à l'endroit selon leur orientation EXIF et réduites à la taille choisie dans les paramètres (1536 pixels de côté long par défaut). La vignette affichée dans la liste n'est jamais envoyée au modèle.

Chaque fichier est lu uniquement selon son extension (un `.jpg` n'est lu que comme un JPEG) et seuls les formats photo ci-dessus sont acceptés : SVG, PostScript, PDF et autres formats ne sont pas lus, et les images de plus de 60 000 pixels de côté ou de plus de 64 images sont refusées.

## 12. En cas de problème

Voir aussi la [FAQ](faq.md). Emplacement des fichiers, réglages de `settings.json`, contenu de la base et dépannage avancé : [documentation technique](documentation-technique.md).

**Quitter pendant une tâche.** Vous pouvez fermer PhotoDeepView à tout moment, même pendant une indexation ou un export. La tâche en cours est arrêtée (la photo en cours sera refaite la prochaine fois), puis la base est refermée proprement. La fermeture peut prendre quelques secondes : une petite fenêtre « Fermeture en cours, patientez… » reste affichée jusqu'à la fin.


- **« Échec de la connexion » dans les paramètres** : vérifiez que le serveur d'IA est démarré, que l'adresse et le port sont justes, et qu'aucun pare-feu ne bloque l'accès depuis un autre ordinateur.
- **« Recherche en langage naturel indisponible »** : le modèle d'embeddings n'est pas téléchargé (dans le serveur ou dans les modèles intégrés), ou le serveur ne répond pas. Ouvrez **Paramètres › Recherche** et cliquez sur **Tester** : le message indique le problème. La recherche par mots-clés fonctionne en attendant. Si le message parle d'un modèle non chargé, voyez « Modèle non chargé dans LM Studio » à la section sur la recherche.
- **Message sur la mémoire avec le modèle intégré** : fermez d'autres applications (LM Studio, par exemple) ou choisissez un modèle plus léger (section 1 bis).
- **PhotoDeepView s'est fermé pendant que le modèle intégré travaillait** : choisissez un modèle plus léger, ou réessayez avec **Tester** dans **Fichier › Modèles d'IA intégrés…**.
- **Aucun lien Lightroom** : vérifiez le dossier des catalogues, puis relancez une indexation. Pour un catalogue créé sur l'autre système, ajoutez une correspondance de disques.
- **Erreur inattendue** : elle est notée dans le journal des erreurs (voir ci-dessous).

### Journal des erreurs

Le menu **Aide › Journal des erreurs…** ouvre le dossier `logs` du dossier des données :

- macOS : `~/Library/Application Support/PhotoDeepView/logs/`
- Windows : `%LOCALAPPDATA%\PhotoDeepView\logs\`

Il contient un fichier par jour, nommé `photodeepview-AAAA-MM-JJ.log`, gardé 14 jours. L'écran affiche une cause courte ; le fichier garde le détail complet (type d'erreur, erreurs internes, pile d'appels, photo et serveur concernés), ainsi que les reconnexions et les nouvelles tentatives. Il contient les chemins de vos photos, mais aucune clé d'API : vous pouvez le joindre à un signalement de problème.

Quelques causes courtes affichées à l'écran :

- **Connexion refusée** : LM Studio ou Ollama est-il lancé, avec le serveur démarré ?
- **Erreur 404** : vérifiez le modèle choisi dans Paramètres.
- **Erreur 401 ou 403** : vérifiez la clé d'API.
- **Serveur occupé ou surchargé** : PhotoDeepView réessaie, puis passe à la photo suivante.
- **Image illisible** : le fichier est abîmé ou son format n'est pas pris en charge.
- **Fichier introuvable** : la photo a été déplacée, renommée ou supprimée, ou son disque est débranché.

### Rechercher une mise à jour

PhotoDeepView ne se connecte **jamais** à Internet de lui-même. Il ne le fait que lorsque vous le demandez : pour indexer un site web, télécharger un modèle intégré depuis Hugging Face ou rechercher une mise à jour. Pour savoir s'il existe une version plus récente, choisissez **Aide › Rechercher une mise à jour…**. Le logiciel lit alors la liste publique des versions sur GitHub, une seule fois, sans envoyer aucune information sur vous ni sur vos photos. Il indique si vous avez la dernière version, ou propose d'**ouvrir la page de la nouvelle version** dans votre navigateur. Rien n'est téléchargé ni installé automatiquement : vous téléchargez vous-même la nouvelle version, comme la première fois (voir la [Mise en route](mise-en-route.md)). Vos bases et vos réglages sont conservés.

**À propos.** Le menu **Aide › À propos…** (et, sur macOS, le menu de l'application) affiche le nom du logiciel, sa version, son auteur et sa licence, avec un lien pour [soutenir mon travail](soutenir.md). L'icône du logiciel, un papillon blanc sur des fougères, est une de mes photos : elle n'est pas sous licence libre (© Micg, [tous droits réservés](../packaging/icon/LICENSE-ICON.md)).

![À propos](images/a-propos.png)

---

PhotoDeepView, par Micg ([www.raga.photos](https://www.raga.photos)). Logiciel libre sous [licence MIT](../LICENSE.fr.md) (sauf l'icône, © Micg, tous droits réservés), fourni « en l'état », sans aucune garantie : vous l'utilisez sous votre propre responsabilité. Pour soutenir mon travail : [contribution libre](soutenir.md).
