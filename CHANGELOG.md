# Historique des versions

## 2.13.0 — Analyse par l'IA au clic droit, avec le modèle de votre choix

- Nouveau sous-menu **Analyse par l'IA** au clic droit sur une ou plusieurs photos : **Description…**, **Contenu détaillé…** ou les deux, même si elles sont déjà analysées.
- Une fenêtre montre ce qui existe et quel modèle l'a fait. Vous choisissez le modèle, sans changer vos Paramètres, et refaites tout ou seulement ce qui manque ou vient d'un autre modèle.
- Ce qui a été corrigé à la main reste protégé, sauf si vous cochez la case pour le remplacer.
- La version remplacée est gardée (5 au plus par photo) : **Revenir à la version précédente…** la remet.
- **Redécrire**, **Analyser le contenu en détail** et **Décrire en priorité** sont regroupés dans ce sous-menu.
- La base passe au schéma 34 (copie de sécurité automatique avant la mise à jour) ; les versions précédentes ne pourront plus l'ouvrir.

## 2.12.0 — Un modèle d'IA intégré, sans autre logiciel

- PhotoDeepView peut maintenant faire tourner lui-même un modèle d'IA : **LM Studio ou Ollama ne sont plus obligatoires**. Ils fonctionnent comme avant : c'est un choix.
- Nouvelle fenêtre **Fichier › Modèles d'IA intégrés…** : elle examine l'ordinateur, conseille un modèle, télécharge, teste et supprime. Elle s'ouvre une fois au premier lancement d'une nouvelle installation.
- Modèles proposés : Qwen3-VL 2B, 4B et 8B pour les descriptions, bge-m3 pour la recherche en langage naturel. Description et recherche se choisissent séparément.
- Les fichiers viennent de Hugging Face, seulement quand vous le demandez. Leur version est fixée et leur empreinte vérifiée. Un téléchargement interrompu reprend.
- Puce graphique utilisée sur Mac Apple Silicon (Metal) et sous Windows avec une carte compatible (Vulkan). Avec le processeur seul, c'est très lent : à réserver à une petite photothèque.
- La mémoire libre est vérifiée avant de charger le modèle, et il est libéré après 10 minutes sans utilisation.
- Si le moteur fait fermer l'application, le même modèle n'est pas rechargé tout seul au lancement suivant.
- Moteur livré avec l'application : LLamaSharp et llama.cpp (licence MIT).

## 2.11.1 — La vue liste montre l'information du tri choisi

- En vue liste, sous le nom de chaque photo, une ligne rappelle ce qui sert au tri : la **date de prise de vue** (ou la date du fichier si la photo n'en a pas), le **dossier**, ou la **date d'indexation**, selon l'ordre choisi à côté de « Figer la vue ».
- La date de première indexation est maintenant gardée dans la base (schéma 33). Pour les photos indexées avant cette version, c'est la date de la dernière mise à jour de leur fiche, la seule connue.

## 2.11.0 — Toute la base dans la liste, ordre au choix, fichiers qui ne sont pas des photos ignorés

- **Plus de limite à 2000 photos.** Sans recherche, la liste et la grille ne montraient que les 2000 photos les plus récemment indexées (« 2000 photos affichées sur 70 376 »). Sur une grande base, le défilement ne montrait donc jamais les autres : si les dernières indexées étaient des boutons de logiciels, on ne voyait qu'eux. La liste contient maintenant toute la base ; les fiches ne sont lues que pour les lignes affichées, par paquets de 200, et les fichiers ne sont vérifiés (« Hors ligne », « Introuvable ») qu'à l'affichage.
- **Ordre au choix**, à côté de « Figer la vue » : date de prise de vue (par défaut, les plus récentes d'abord ; date du fichier si la photo n'en a pas), dossier, ou date d'indexation (l'ordre d'avant). Le choix est gardé ; la recherche en langage naturel garde son classement par pertinence.
- **Fichiers ignorés par l'indexation** (Paramètres › Exclusions), actifs par défaut et modifiables : dossiers de développement et de système (node_modules, .git, Program Files, AppData…), dossiers de logiciels (qui contiennent un .exe ou une .dll, et paquets .app) et images de moins de 300 pixels de côté (les RAW ne sont jamais écartés pour leur taille). Le dossier de photos choisi n'est jamais ignoré lui-même. La surveillance des dossiers suit les mêmes règles.
- Pour les photos déjà indexées, la case **Après l'enregistrement, chercher les photos déjà indexées que ces règles écartent** les propose pour la corbeille (restaurables ; les fichiers ne sont jamais touchés).
- **Tests de l'interface** : un nouveau projet de tests ouvre la vraie fenêtre principale sans écran et vérifie le défilement jusqu'à la dernière photo (liste et grille), les vignettes après défilement, l'ordre, et la liste pendant l'indexation (sélection et fiche en cours gardées, « Figer la vue »). Ils tournent dans la CI à chaque PR.

## 2.10.15 — La liste suit l'indexation quand « Figer la vue » est décochée

- Depuis la 2.10.5, quand plus de 50 nouvelles photos arrivaient d'un coup pendant l'indexation, elles n'étaient qu'annoncées par « N nouvelle(s) image(s) : afficher », même avec « Figer la vue » décochée. Pendant une première indexation, presque tous les groupes dépassent 50 photos : la liste restait sur les photos du début et semblait figée, même en la faisant défiler. Maintenant, sans « Figer la vue », la liste est refaite d'un coup, au plus toutes les 10 secondes (même recherche, mêmes filtres). La photo sélectionnée reste sélectionnée et une modification en cours dans sa fiche n'est pas perdue. Le bouton « N nouvelle(s) image(s) » ne sert plus qu'avec « Figer la vue » cochée.

## 2.10.14 — Liste et grille : les vignettes suivent le défilement

- Sous Windows surtout, après un défilement dans la liste ou la grille, les nouvelles photos restaient sans vignette, comme si l'affichage était figé. Les vignettes étaient calculées dans l'ordre des demandes, deux à la fois : chaque ligne qui passait à l'écran pendant le défilement s'ajoutait à la file, et les photos réellement affichées attendaient derrière des centaines d'autres, chacune lue depuis l'original (lent sur un disque externe, un partage réseau ou avec l'antivirus). Maintenant, les photos à l'écran passent en premier, et une photo qui a quitté l'écran avant son tour n'est plus calculée.
- La vérification et la lecture des fichiers pour les vignettes se font hors de l'affichage : un disque en veille ne bloque plus le défilement.

## 2.10.13 — Doublons : mémoire et rapidité sur une grande base

- La fenêtre **Doublons et photos similaires** ne charge plus d'un coup les fiches et les vignettes de toutes les photos : avec 60 000 photos, la mémoire dépassait 20 Go et continuait de grimper, même fenêtre fermée. La liste est maintenant virtualisée (seuls les groupes à l'écran chargent leurs vignettes, 40 au plus par groupe), le calcul se fait en arrière-plan, et tout est arrêté à la fermeture de la fenêtre.
- Les groupes ne s'enchaînent plus : A proche de B, B proche de C… réunissait des milliers de photos sans rapport. Chaque photo d'un groupe est maintenant proche de la photo de référence du groupe ; une rafale couvre au plus 30 secondes.
- **Même fichier indexé plusieurs fois** : sous Windows et macOS, un chemin écrit avec d'autres majuscules (« D:\Photos » et « d:\photos ») créait une seconde fiche pour le même fichier. L'indexation retrouve maintenant la fiche existante (schéma 32 : index sans casse sur les chemins), et la fenêtre Doublons signale ces groupes « Indexée plusieurs fois » avec un bouton **Nettoyer les photos indexées plusieurs fois…** (fiches en trop à la corbeille, sans exclusion).

## 2.10.12 — Personnes : jusqu'à 1000 visages à confirmer à la fois

- Onglet **À confirmer** : le champ **Visages affichés** règle combien de visages sont montrés à la fois, de 20 à 1000 (60 par défaut). Les visages déjà cochés le restent quand la valeur change. **Tout cocher**, Maj+clic et **Oui / Non pour les N cochée(s)** portent sur tous les visages affichés. Le nombre total à confirmer est indiqué à côté (« 60 affichés sur 25 000 »). La valeur est gardée jusqu'à la fermeture de l'application.

## 2.10.11 — Sélection comme dans le Finder, moins d'erreurs « database is locked », message de fermeture

- Personnes, onglet **À confirmer** : un clic sur un visage le sélectionne (cadre de couleur), **Maj+clic** sélectionne tous les visages entre le dernier cliqué et celui-ci, **Cmd+clic** (Mac) ou **Ctrl+clic** (Windows) ajoute ou retire un visage. Les cases à cocher restent disponibles.
- Passe rapide : les liens Lightroom d'une photo inchangée ne sont plus réécrits à chaque fois. Ces milliers d'écritures inutiles, sur plusieurs fils à la fois, pouvaient faire attendre un fil plus de 30 s plusieurs fois de suite, d'où des rafales de « database is locked ». Si la base reste occupée, la photo est reprise jusqu'à 8 fois, avec une attente croissante, avant d'être comptée en erreur.
- Si la fermeture précédente n'a pas pu vider le journal de la base (fichier `-wal`), il est vidé à l'ouverture suivante, avant toute indexation.
- À la fermeture, une petite fenêtre « Fermeture en cours, patientez… » s'affiche jusqu'à ce que la base soit refermée.

## 2.10.10 — Personnes : Oui ou Non pour plusieurs visages en une fois

- Onglet **À confirmer** : chaque visage a une case à cocher (un clic sur le visage la coche aussi). **Tout cocher / décocher**, puis **Oui pour les N cochée(s)** ou **Non pour les N cochée(s)** répond pour tous les visages cochés en une fois.
- Les onglets **À confirmer** et **Sans nom** sont visibles dès l'ouverture de la fenêtre : sur macOS, il fallait l'agrandir pour les voir.

## 2.10.9 — Plus d'erreurs « database is locked » pendant la passe rapide

- Correction de la 2.10.7 : le vidage régulier du journal de la base attendait que plus personne ne lise, en bloquant les écritures pendant ce temps. Pendant une passe rapide, cela pouvait durer assez longtemps pour que des photos soient comptées en erreur (« database is locked »). Le vidage régulier ne bloque plus jamais les écritures ; le journal reste limité à 64 Mo et il est vidé complètement à la fermeture.
- Une photo qui tombe sur une base momentanément occupée est reprise un peu plus tard (jusqu'à 3 fois) au lieu d'être comptée en erreur.
- Les messages « Fichier vide » et « Fichier abîmé » ne sont plus précédés de « Erreur de lecture ou d'écriture ».

## 2.10.8 — Fichiers vides ou abîmés signalés une seule fois

- Un fichier vide (0 octet) ou dont le début ne contient que des zéros (copie interrompue, disque abîmé) est signalé une fois avec un message clair, « Fichier vide » ou « Fichier abîmé », puis n'est plus relu à chaque indexation tant que sa taille et sa date ne changent pas. Le fichier n'est jamais modifié. S'il est remplacé par une bonne copie, il est indexé normalement.
- À la fermeture, le journal de la base est vidé même si une tâche de fond lisait encore la base.
- Base : schéma 31 (table `damaged_files`, copie de sécurité automatique avant la mise à jour). Les chemins de ces fichiers ne sont pas gardés dans une archive anonymisée.

## 2.10.7 — Journal de la base vidé régulièrement, reprise entre serveurs fiable

- Le journal de la base (fichier `-wal` à côté de la base) gardait la taille de son plus gros pic (822 Mo après une indexation interrompue). Il est maintenant ramené à 64 Mo au plus après chaque point de contrôle, vidé au démarrage et toutes les heures, et la fermeture lui laisse jusqu'à 30 s pour se vider.
- Avec deux serveurs d'IA, quand l'un est en panne et que l'autre reprend sa photo, cette photo n'est plus comptée en erreur par intermittence.

## 2.10.6 — Mémoire : vignettes chargées à la demande

- La liste gardait en mémoire la vignette de chaque photo affichée : avec 100 000 photos, l'application montait à plusieurs Go et privait le modèle d'IA local de mémoire (descriptions refusées par LM Studio). Les vignettes sont maintenant chargées quand une ligne s'affiche, et au plus 1500 restent en mémoire ; les plus anciennement vues sont libérées et relues si on y revient.

## 2.10.5 — Grands groupes de nouvelles photos annoncés plutôt qu'insérés

- Pendant l'indexation, quand plus de 50 nouvelles photos arrivent d'un coup, elles ne sont plus insérées une à une en tête de la liste : le bouton **N nouvelles images** les annonce et les affiche d'un clic. Les photos déjà affichées sont toujours mises à jour sur place.

## 2.10.4 — Plus de blocage pendant l'indexation avec une grande liste

- Correction de la 2.10.3 : avec des dizaines de milliers de photos affichées, l'ajout des photos indexées recalculait la position de toute la liste après chaque photo. La fenêtre se figeait et l'indexation s'arrêtait. Les positions sont maintenant calculées une seule fois par groupe.

## 2.10.3 — Priorités de l'IA plus lisibles pendant la description

- Avec des priorités de l'IA et « continuer avec les autres photos », le bandeau annonce maintenant « Description par l'IA : 1528 photo(s) prioritaire(s), puis 93508 autre(s) » au lieu du seul total, qui laissait croire que les priorités étaient ignorées.
- Les erreurs de la passe rapide restent affichées pendant la description, mais précédées de « Passe rapide : », pour ne plus les confondre avec des photos décrites par l'IA hors priorités.
- **Quitter** ferme l'application du premier coup : les fenêtres et questions encore ouvertes sont fermées d'abord, le classement de démarrage s'arrête, la dernière sauvegarde du travail humain ne peut plus retarder la fermeture de plus de quelques secondes, et l'application s'arrête même si une fenêtre est restée ouverte.
- **Photos Olympus en erreur** (« startIndex ('-2') must be a non-negative value ») : une balise que la bibliothèque de métadonnées ne sait pas décrire (réglages Olympus vides) garde sa valeur brute au lieu de faire échouer toute la photo. Réindexez le dossier pour récupérer ces photos.
- **Fenêtre plus fluide pendant l'indexation** : les photos qui viennent d'être indexées sont ajoutées à la liste par petits groupes, et lues dans la base hors du fil de l'interface (une lecture par photo, avec plusieurs photos traitées à la fois, faisait « mouliner » la fenêtre).

## 2.10.2 — Nature détectée visible dans la liste

- La liste **Nature** de la fiche affiche la nature détectée, par exemple « Automatique (Photo) », au lieu d'un simple « Automatique ».
- La fiche affichée se met à jour quand le classement des photos déjà indexées se termine, au démarrage.
- **Nature non déterminée** (photos sans appareil dans l'EXIF) : au démarrage, PhotoDeepView propose une fois d'analyser ces images (Analyser maintenant, Plus tard, Ne plus proposer). Aussi dans **Fichier › Déterminer la nature des photos (analyse des images)…**.
- **Aperçus hors ligne** : au-delà de 200 aperçus manquants, PhotoDeepView demande avant de les préparer (Préparer maintenant, Plus tard, Ne plus préparer) au lieu de relancer seul la préparation sur toutes les photos des disques externes à chaque démarrage.
- **Paramètres** : enregistrer la fenêtre Paramètres n'annule plus les réglages changés ailleurs pendant qu'elle était ouverte ; le nombre de cœurs est enregistré tel quel ; deux enregistrements simultanés ne se gênent plus ; un fichier de réglages illisible est mis de côté (settings.json.illisible-…) et signalé dans le journal au lieu d'être remplacé en silence par les valeurs par défaut.

## 2.10.1 — Nature des photos déjà indexées sans réindexation

- Les photos indexées avant la 2.10 sont classées au démarrage, en arrière-plan, d'après les métadonnées déjà enregistrées dans la base : plus aucun fichier n'est relu. En 2.10.0, relancer l'indexation relisait chaque fichier et analysait chaque image, ce qui ressemblait à une réindexation complète.
- Pas de changement de schéma (30).

## 2.10.0 — Distinguer les photos des illustrations, dessins et images IA

- Nouvelle **nature de l'image** : Photo, Illustration, Dessin ou peinture, Capture d'écran, Document scanné, Image générée par IA ou Inconnue. Pastille en tête de fiche, liste **Nature** pour corriger (choix protégé, gardé dans la sauvegarde du travail humain, **Automatique** pour revenir aux indices).
- Trois indices combinés : **métadonnées** pendant la passe rapide (appareil photo dans l'EXIF, fichier RAW, type de source IPTC, signature C2PA, logiciel créateur, nom de fichier ou taille d'écran des captures), **modèle d'IA** (ligne « NATURE: » demandée à la fin de chaque description, retirée du texte enregistré) et **analyse locale** de l'image (aplats, page de document, nuances). Confiance et raison affichées dans la fiche.
- Photos déjà indexées : nature cherchée à la prochaine indexation de leur dossier.
- Langage de filtres : champ `nature` (`? nature:photo`, `? pas nature:photo`), utilisable dans les priorités de l'IA ; attribut d'export **Nature de l'image**.
- Base : schéma 30 (table `photo_nature`, copie de sécurité automatique avant la mise à jour).

## 2.9.1 — Fenêtre Personnes rapide avec beaucoup de photos

- La comparaison des visages sans nom utilise tous les cœurs du processeur et affiche son avancement en pourcentage.
- Les groupes de visages sont gardés dans la base : aux ouvertures suivantes, seuls les nouveaux visages sont comparés. **Recalculer les groupes** refait la comparaison complète.
- **Oui**, **Non**, **Nommer…** et **Ignorer** répondent tout de suite : plus de nouveau calcul complet après chaque réponse, les écritures dans la base se font en arrière-plan.
- Suggestions « À confirmer » : au plus 64 visages par personne sont comparés (répartis sur toute sa liste).
- Base : schéma 29 (table `face_groups`, copie de sécurité automatique avant la mise à jour).

## 2.9.0 — Archive à partager, anonymisée et chiffrée

- **Fichier › Sauvegarde et transfert › Exporter une archive à partager…** : toute la base, les photos affichées ou la sélection, dans une archive `.pdvarchive` préparée sur une copie (la base ouverte n'est jamais modifiée).
- **Anonymisation** (chaque point se décoche) : noms des personnes remplacés par « Personne 1 »… partout (visages, descriptions, analyses, chat, textes de publication, traductions, mots-clés, séries, requêtes) ; empreintes et images des visages retirées ; GPS et lieux retirés ; numéros de série, propriétaire, auteur, copyright et contacts retirés des métadonnées ; acheteurs et lieux de vente retirés ; dossiers racine masqués ou tous les noms de dossiers et de fichiers remplacés. Toujours retirés : corbeille, dossiers exclus, adresses des serveurs d'IA. Index plein texte reconstruit et base compactée : rien de retiré ne reste dans le fichier.
- **Aperçus** joints (512, 1024 ou 1600 px), réencodés sans aucune métadonnée ; à l'import, ils permettent de consulter les photos sans leurs fichiers.
- **Chiffrement AES-256-GCM** par mot de passe (PBKDF2-SHA-256, 600 000 itérations, blocs authentifiés : archive modifiée ou tronquée refusée). À l'import, le mot de passe est demandé ; l'archive déchiffrée temporaire est effacée ensuite.
- Import : noms d'aperçus, tailles et formats vérifiés (seuls des JPEG nommés par une empreinte valide sont acceptés).
- Pas de changement de schéma (28).

## 2.8.0 — Comparer les descriptions entre modèles

- **Fichier › Comparer les descriptions entre modèles…** (et clic droit › **Comparer avec le modèle actuel…**) : après un changement de modèle d'IA, le modèle actuel rédige des **propositions** pour des photos déjà décrites (décrites par un autre modèle, sélection, photos affichées ou décrites par un modèle précis), **sans rien remplacer**. La fenêtre montre l'ancienne et la nouvelle description côte à côte, texte retiré et ajouté en couleur, avec le pourcentage de texte commun ; tri par écart. Prendre la nouvelle ou garder l'ancienne, photo par photo ou par lot (cases à cocher).
- **Résultats validés protégés** : les fiches corrigées à la main sont écartées par défaut et ne sont jamais remplacées par lot (une par une, après confirmation) ; une proposition dont la description a changé entre-temps est « dépassée » et ne peut plus être prise ; les descriptions remplacées sont gardées (5 par photo) et **Revenir en arrière** annule le dernier lot.
- Langage de filtres : nouveaux champs `modèle` (modèle qui a rédigé la description) et `proposition` (oui/non).
- Après un changement de modèle dans les Paramètres, la ligne d'état indique combien de photos ont été décrites par un autre modèle.
- Base : schéma 28 (tables `description_proposals` et `description_history`, copie de sécurité automatique avant la mise à jour).

## 2.7.0 — Langage de filtres, requêtes enregistrées, emplacements des photos

- **Langage de filtres** : une recherche qui commence par `?` est une requête précise sur les métadonnées et le travail de classement, par exemple `? personne:Marie et note>=4 pas motclé:mariage` ou `? appareil:"Z 8" et (focale<35 ou orientation:paysage) tri:date-`. 30 champs (appareil, objectif, focale, ouverture, ISO, vitesse, note, étiquette, dimensions, orientation, proportions, date, année, mois, personne, visages, mot-clé, série, catalogue Lightroom, emplacement, nom, type, état du fichier, description, éléments, décrite, corrigée, GPS), opérateurs `: = != < > <= >= ~`, `et`/`ou`/`pas` (ou `&& || !`), parenthèses, `*` pour « a une valeur », tri. Les mots sont ceux de la langue de l'interface ; l'anglais est toujours accepté. Après `|`, une recherche ordinaire ou en langage naturel porte sur les photos filtrées. Saisie assistée (champs, mots et valeurs de la base), erreurs signalées à l'endroit en cause, bouton **?** d'aide avec exemples à essayer.
- **Sécurité** : chaque requête est analysée et vérifiée avant d'être exécutée (liste fermée de champs et d'opérateurs, types contrôlés), les valeurs sont passées à part, jamais dans la commande, l'exécution se fait en lecture seule, avec des limites (1000 caractères, 40 conditions, 5 secondes, 100 000 résultats). Pas de mode SQL.
- **Mes requêtes** (bouton ★) : enregistrer, relancer, transformer en collection intelligente ou en critère des priorités de l'IA, supprimer. Enregistrées sous une forme indépendante de la langue et incluses dans la sauvegarde du travail humain. Les critères de priorité de l'IA acceptent aussi une requête de filtres.
- **Emplacements des photos** (Fichier › Sauvegarde et transfert) : table de correspondance des anciens et nouveaux dossiers (Mac ↔ Windows compris) avec **aperçu** sans rien modifier (photos et catalogues Lightroom retrouvés, introuvables, conflits), copie de la base avant d'appliquer, correspondances retenues. Le même aperçu est proposé à l'import d'une archive.
- **Fichiers déplacés retrouvés en trois étapes** : même nom, taille et date de prise de vue ; même date et même image (fichier renommé ou réenregistré, à vérifier, décoché par défaut) ; contenu identique. Chaque fichier retrouvé se coche ou se décoche avant de relier.
- Les boutons Emplacements et Recherche avancée ont leur propre ligne au-dessus de la liste (Figer la vue n'est plus masqué).
- Base : schéma 27 (table `saved_queries`, copie de sécurité automatique avant la mise à jour).

## 2.6.0 — Travail humain protégé, corbeille, recherche avancée, priorités de l'IA

- **Principe : votre travail ne dépend jamais de l'IA.** Le travail humain (noms des personnes, fiches et inventaires corrigés, réponses du chat gardées, séries, mots-clés ajoutés ou rangés, tirages et ventes, textes de publication, traductions corrigées, collections, exclusions) est **sauvegardé automatiquement** dans un fichier JSON lisible : à l'ouverture, toutes les heures et à la fermeture, seulement s'il a changé, un fichier par jour, 30 jours gardés. Chaque photo y est reconnue par l'empreinte de son contenu (SHA-256), pas par son chemin. **Fichier › Sauvegarde et transfert › Travail humain…** choisit le dossier et **réapplique** une sauvegarde après une reconstruction complète ou sur un autre ordinateur, avec un aperçu (photos retrouvées, non retrouvées, conflits) ; rien n'est effacé, et une fiche déjà corrigée dans la base n'est remplacée que si vous le demandez. Les noms des visages pas encore détectés sont posés à la détection.
- **Corbeille** (Fichier › Corbeille…) : supprimer des photos de l'index les met à la corbeille avec toute leur fiche, restaurable pendant 30 jours (réglable de 1 à 365). Les fichiers originaux ne sont jamais touchés.
- **Quatre états des fichiers** : Disponible, Disque hors ligne, Déplacée (retrouvée ailleurs, à confirmer) et Introuvable. Fichier › Vérifier les fichiers… les enregistre ; les introuvables vont à la corbeille plutôt que d'être effacés.
- **Recherche avancée** : bouton au-dessus de la liste. Appareil, objectif, focale, ouverture, ISO, vitesse, dates, orientation, format, visages et état du fichier, combinés à la recherche classique ou en langage naturel, et enregistrés avec les collections. Les critères s'écrivent aussi dans le champ : `85mm`, `24-70mm`, `f/1.8`, `ISO 3200+`, `1/1000 s`, `format portrait`, `3:2`. Les photos déjà indexées en profitent sans réindexation.
- **Priorités de la description par l'IA** : une file de critères (année ou dates, dossiers, disques externes branchés, note et étiquette XMP, catalogue Lightroom, série, collection, personnes, mot-clé, appareil, objectif, type de fichier, photos récentes), chacun avec son ordre interne ; ensuite l'IA continue avec les autres photos ou s'arrête. Préréglages enregistrables. Clic droit › **Décrire en priorité** et **Fichier › Décrire d'abord les photos affichées**.
- Base : schéma 26 (copie de sécurité automatique avant la mise à jour).

## 2.5.0 — Passe rapide sur plusieurs cœurs

- **Plusieurs photos à la fois sans IA** : la passe rapide (et toute indexation sans IA) traite plusieurs photos en même temps, chacune avec sa connexion à la base. Par défaut la moitié des cœurs de l'ordinateur ; réglable dans Paramètres › Modèle d'IA › Cœurs utilisés par la passe rapide (de 1 au nombre de cœurs). Le bandeau indique « — N photos à la fois » et la ligne « cet ordinateur » montre toutes les photos en cours. La description par l'IA reste à une photo à la fois par serveur.

## 2.4.0 — Indexation plus rapide

- **Passe rapide, puis l'IA** (nouveau réglage à côté de « Décrire avec l'IA », choisi par défaut) : toutes les photos sont d'abord indexées sans IA (métadonnées, empreinte, couleurs, visages, lien Lightroom), ce qui prend quelques minutes même pour des milliers de photos ; elles sont aussitôt consultables et cherchables par nom, date, appareil, lieu ou personne. L'IA décrit ensuite les photos qui n'ont pas de description, sans refaire le travail de la première passe. Autres choix : « Passe rapide seulement (l'IA plus tard) » et « Une seule passe (photo par photo) », le fonctionnement d'avant.
- **Fichier › Décrire les photos sans description** : lance la passe IA quand vous le voulez (la nuit par exemple), sur toutes les photos de la base qui attendent leur description. Les fichiers d'un disque débranché sont laissés pour plus tard.
- **Dossiers prioritaires** : un bouton ↑ monte un dossier dans la liste ; l'IA décrit les photos dans l'ordre de la liste, le premier dossier d'abord.
- **Taille de l'image envoyée au modèle** visible à côté du bouton d'indexation : 768, 1024, 1280, 1536 (par défaut) ou 2048 px. Plus petit = plus rapide. C'est le même réglage que dans Paramètres › Modèle d'IA.
- Une nouvelle indexation sans IA ne relit plus les photos déjà indexées et inchangées.

## 2.3.0 — Auto-complétion des noms

- **Nommer et renommer une personne** (Fichier › Personnes…) : les noms déjà connus sont proposés à mesure de la saisie. La liste se réduit à chaque lettre, les personnes les plus souvent nommées en tête avec leur nombre de visages. Le début du nom ou d'un de ses mots suffit (« el » trouve Élodie Martin et Marc Eliot), accents et majuscules ignorés. Flèches puis Entrée pour choisir, Entrée pour valider. Une ligne sous la saisie indique si le nom rejoint une personne existante ou en crée une nouvelle, pour éviter les doublons.

## 2.2.1

- **Vitesse d'indexation corrigée** : les photos déjà décrites et inchangées, sautées en une fraction de seconde, étaient comptées comme des images traitées, ce qui donnait des chiffres impossibles (plus de 1000 images/min). Seules les photos décrites ou analysées par le modèle comptent maintenant (ou indexées, sans IA), et la moyenne « depuis le début » part de la première d'entre elles. Les mesures de la fenêtre Performances des modèles n'étaient pas touchées : elles ne portent que sur les vraies réponses du modèle.

## 2.2.0 — Suivi et confort

- **Vitesse en direct** : pendant l'indexation, le bandeau affiche à côté du compteur le nombre d'images par minute sur les 5 dernières minutes et depuis le début (le temps de pause n'est pas compté).
- **Photo en cours et vitesse par serveur** : une ligne par serveur d'IA, avec son adresse et son adresse IP entre parenthèses, le chemin complet de la photo en cours et sa vitesse (images/min et nombre de photos traitées). Sans IA, la ligne s'appelle « cet ordinateur ». Les erreurs n'apparaissent plus que s'il y en a, avec leur nombre et la dernière.
- **Bandeau d'indexation repliable** (bouton ▾/▸) : replié, il tient sur une ligne avec le titre, le compteur et la vitesse. **Zone « Dossiers de photos » repliable** : repliée, elle montre le nombre de dossiers. Les deux choix sont gardés d'une fois à l'autre.
- **Figer la vue** : case au-dessus de la liste. Cochée, la liste ou la grille ne change plus pendant l'indexation ; un bouton « N nouvelle(s) image(s) : afficher » les ajoute quand vous le décidez (décocher la case fait de même).
- **Fichier › Imprimer…** (Cmd+P / Ctrl+P) : prépare la planche-contact PDF des photos sélectionnées ou de la liste, puis l'ouvre dans le lecteur PDF du système pour choisir l'imprimante et imprimer. Ces PDF sont gardés 7 jours dans le dossier `impression` des données.
- **Fichier › Performances des modèles…** : durée des réponses de chaque modèle sur chaque serveur, mesurée pendant l'indexation (description) et l'analyse détaillée : nombre de réponses, échecs, moyenne, médiane, plus rapide, plus lente, images par minute, dernière mesure, avec un choix de période. Un **test de vitesse** fait décrire les mêmes photos (tirées au hasard, ou la sélection) par les serveurs cochés, l'un après l'autre, sans rien enregistrer dans les fiches. « Effacer les mesures » remet les compteurs à zéro.
- Base en version 25 (table `model_timings`, sauvegarde automatique avant migration).

## 2.1.0 — Fiabilité

- **Reconnexion automatique aux serveurs d'IA** : si LM Studio ou Ollama ne répond plus pendant une tâche (application fermée, ordinateur en veille, réseau coupé), la photo n'est plus comptée en erreur. PhotoDeepView contrôle le serveur à intervalles croissants (5 s, 10 s, 20 s, 40 s, 1 min, puis toutes les 2 min) avec une requête légère (liste des modèles) et renvoie la demande dès qu'il répond. Un bandeau orange indique le serveur en panne, la cause, la durée et le prochain contrôle, puis « reconnecté ». Un serveur occupé (erreurs 429, 500, 502, 503, 504) a droit à deux nouvelles tentatives ; un délai dépassé avec un serveur qui répond reste une erreur pour cette photo (modèle trop lent).
- **Plusieurs serveurs** : quand il n'y a plus de photos à distribuer, un serveur qui fonctionne reprend la photo d'un serveur en panne. Au-delà de l'attente maximale (Paramètres › IA, 30 minutes par défaut), un serveur en panne rend sa photo et s'arrête ; si tous sont en panne, l'indexation s'arrête proprement et les photos restantes sont traitées à la prochaine.
- **Pas de mise en veille pendant les tâches** (Paramètres › IA, coché par défaut) : macOS `caffeinate`, Windows `SetThreadExecutionState`, Linux `systemd-inhibit`. L'écran peut s'éteindre. Sur un Mac portable, fermer l'écran met encore en veille sur batterie.
- **Journal des erreurs** (Aide › Journal des erreurs…) : l'interface affiche une cause courte en français (connexion refusée, modèle introuvable, clé d'API refusée, serveur occupé, image illisible, fichier introuvable…), le détail complet (type d'erreur, erreurs internes, pile d'appels, fichier et serveur concernés) va dans un fichier par jour du dossier `logs` des données, gardé 14 jours. Les reconnexions et nouvelles tentatives y sont aussi notées. Remplace l'ancien `errors.log`.
- Correction : un serveur qui tombait pendant une demande pouvait, avec plusieurs serveurs, bloquer la fin de l'indexation.

## 2.0.3

- **« Chercher l'original à nouveau » montre ce qu'il fait** : une barre animée et une phrase dans la fiche (« Recherche de l'original dans la bibliothèque… », puis « L'IA locale compare l'image avec N photo(s) ressemblante(s)… »), puis le résultat : original retrouvé, confirmé par l'IA, lien probable avec son pourcentage, aucune photo ressemblante, ou signatures visuelles manquantes. Le bouton est désactivé pendant la recherche, qui ne bloque plus l'interface. Une nouvelle demande fait juger à nouveau les candidats par l'IA, et une erreur du modèle est affichée au lieu d'être ignorée.

## 2.0.2

- **Liens symboliques en chaîne** : quand la cible d'un lien passe elle-même par un lien (macOS : `/var` → `/private/var`), elle est maintenant résolue à son tour avant de comparer les chemins du cache d'un site. Le test ajouté en 2.0.1 échouait sur Mac pour cette raison.

## 2.0.1

- **Retrait d'un site web sur macOS** : le cache du site n'était pas supprimé quand le chemin de la base passait par un lien symbolique (par exemple `/var` → `/private/var`), car les deux chemins n'étaient pas comparés sous la même forme. Les liens sont maintenant résolus des deux côtés avant de supprimer un fichier ou le cache d'un site.
- **Erreur « no such table: web_candidates »** en cherchant l'original d'une image du web, avec une base passée en version 23 par une préversion de la 2.0 : la base passe en version 24, qui ajoute la table manquante (sauvegarde automatique avant migration).

## 2.0.0

- **Filtre « Emplacements »** : un bouton au-dessus de la liste, avec une case par dossier ou disque à indexer, par site web indexé et, s'il y en a, « Autres emplacements » (dossier retiré de la liste, base importée). Chaque ligne indique son nombre de photos, et « hors ligne » pour un disque débranché ; « seulement » ne garde qu'un emplacement, « Tout afficher » coche tout. Par exemple, décocher `G:\` pour ne voir que les photos de `C:\`. Le filtre s'applique à la recherche classique et en langage naturel (sans relancer l'IA), aux photos semblables et aux listes des autres fenêtres (couleur, frise, personnes, séries…). Les collections intelligentes l'enregistrent avec leur recherche.
- **Indexation des sites web** (Fichier › Sites web…) : donnez l'adresse de votre site et un nombre de pages au plus (200 par défaut). PhotoDeepView lit les pages sans JavaScript (plan du site, puis liens du même site), respecte `robots.txt` et fait une pause entre deux requêtes. Les photos JPEG, PNG et WebP d'au moins 400 pixels sont copiées dans un cache à côté de la base et indexées comme vos photos (description par l'IA, empreinte, couleurs, visages). La fiche indique l'adresse de l'image, ses pages et son texte alternatif.
- **Original retrouvé dans la bibliothèque** : chaque image d'un site est comparée à vos photos sur l'ordinateur, sans IA (même fichier, même image à une autre taille, ou image très ressemblante). La date, l'appareil et le lieu de l'original complètent la fiche de l'image du web. La fiche de l'original indique « Publiée sur le web » avec ses pages. Boutons Afficher l'original, Ce n'est pas l'original, Chercher l'original à nouveau ; clic droit › Lier l'image du web à son original pour le choisir soi-même ; « Afficher mes photos publiées sur le web ».
- **Lien probable avec l'original, même si le nom du fichier a changé** : la comparaison porte sur l'image (empreinte, couleurs, lumière, composition et, si configuré, sujet), jamais sur le nom. Un recadrage ou une retouche donne « Lien probable avec l'original : … (78 %) ». Jusqu'à cinq originaux possibles par image (bouton « Originaux possibles (N) » dans la fiche). Option cochée par défaut : l'IA locale compare l'image du web et l'original côte à côte et confirme ou écarte le lien (trois candidats au plus). Bouton « Rechercher les originaux » par site ; avertissement avec « Calculer maintenant » si des photos n'ont pas de signature visuelle.
- **Mise à jour et retrait d'un site** : les images déjà en cache ne sont pas retéléchargées ; après une lecture complète, les images retirées du site quittent la base et le cache. « Retirer » supprime le site, ses images et son cache, sans toucher vos photos.
- **Sécurité** : une page ne peut pas faire contacter un appareil du réseau local (seul le site donné peut y être) ; formats vérifiés d'après le contenu ; tailles des pages et des images limitées ; plans du site lus sans DTD.
- Base en version 23 (filtre des collections, tables des sites, des images du web et des originaux possibles ; sauvegarde automatique avant migration). Nouvelle dépendance : AngleSharp (MIT), pour lire les pages HTML.

## 1.9.3

- **Prompt de l'analyse détaillée modifiable** : Paramètres › Prompts contient un nouveau bloc « Consigne de l'analyse détaillée (éléments visibles) », avec son bouton « Rétablir le prompt par défaut ». PhotoDeepView ajoute toujours, après votre texte, le format de réponse (JSON avec les catégories fixes, 12 éléments au plus par catégorie) : réécrire le contexte ou le vocabulaire ne peut donc pas empêcher de lire les réponses. Le prompt complet envoyé est enregistré avec chaque analyse. Pour appliquer un nouveau prompt à des photos déjà analysées, sélectionnez-les puis clic droit › « Analyser le contenu en détail… » (la commande sur toute la base ne traite que les photos pas encore analysées).
- **Prompt par défaut plus précis pour le nu artistique** : il explique le contexte (catalogue privé d'un photographe professionnel, photos artistiques dont des nus d'adultes, utilisées seulement pour retrouver les images, donc description exacte et complète, sans censure). Dans « Corps », il demande de nommer précisément seins, tétons, fesses, pubis et sexe (féminin ou masculin) quand ils sont visibles, sans mots vagues (« torse », « buste », « silhouette »). Dans « Vêtements », il demande d'indiquer « nu intégral » ou « nu partiel » et ce qui est nu (« seins nus », « fesses nues »). Les éléments restent enregistrés en français. Auparavant, le modèle les omettait souvent.
- Base en version 22 (nouvelle colonne pour le prompt de l'analyse, sauvegarde automatique avant migration).

## 1.9.2

Version de sécurité, à la suite d'un audit de sécurité du logiciel.

- **Images** : chaque fichier est lu uniquement selon son extension (un `.jpg` n'est lu que comme un JPEG). Seuls les formats photo sont acceptés (JPEG, PNG, WebP, TIFF, HEIC, RAW) ; SVG, PostScript, PDF et formats similaires sont refusés, et aucun programme externe n'est lancé. Les images de plus de 60 000 pixels de côté ou de plus de 64 images sont refusées. Cela empêche un faux `.jpg` de lire une autre image sur le disque.
- **Import d'archive (.pdvarchive)** : une archive venant d'un autre ordinateur est refusée si elle contient des règles inconnues dans sa base ou des empreintes de photo invalides ; les règles connues sont réécrites telles que PhotoDeepView les crée. Les dossiers réseau Windows (`\\serveur\partage\…`) ne sont jamais contactés sans votre accord : la fenêtre d'import propose une case à cocher, sinon l'import est refusé avec un message (faire correspondre ce dossier réseau à un dossier local fonctionne aussi). Windows envoie en effet l'identité de votre session à tout serveur qu'il contacte. L'espace libre sur le disque est aussi vérifié avant l'extraction.
- **Ouvrir le fichier** : n'ouvre que les fichiers photo reconnus, jamais un programme.
- **Export CSV** : les cellules qui commencent par une tabulation ou un retour chariot sont aussi neutralisées (protection contre les formules piégées dans un tableur).
- **Réponses des serveurs** : les réponses des serveurs d'IA et de GitHub sont limitées à 64 Mo.
- **Publication** : les versions GitHub contiennent un fichier `SHA256SUMS.txt` pour vérifier les téléchargements (la marche à suivre est dans les notes de version, avec `shasum -a 256` ou `Get-FileHash`) ; les GitHub Actions sont figées par leur empreinte de commit ; Dependabot propose chaque mois les mises à jour groupées de NuGet et des actions.
- **Vignettes** : une empreinte de photo qui n'a pas 64 caractères hexadécimaux n'est jamais utilisée comme nom de fichier.

## 1.9.1

- **Confidentialité des ventes** : l'attribut d'export « Tirages et ventes » ne contient plus ni prix ni acheteur. Ils ont leur propre attribut, « Prix et acheteurs des ventes (confidentiel) », à cocher exprès. Le préréglage « Complet » n'exporte plus le suivi des tirages et ventes.

## 1.9.0

- **Tirages et ventes** : section dans la fiche (bouton **Gérer…**) et clic droit › Tirages et ventes… pour noter chaque tirage et chaque vente d'une photo : type, date, quantité, format (saisie semi-automatique d'après les formats déjà utilisés), papier ou support, édition limitée (numéro / taille, facultatif), prix total et devise, acheteur, lieu ou occasion, note. Avertissements (⚠) dans la fiche quand un numéro d'édition est vendu deux fois, dépasse la taille de l'édition ou que l'édition est épuisée. Suppression après confirmation. Tout reste dans la base locale, noms des clients compris.
- **Récapitulatif** (Fichier › Tirages et ventes…) : totaux (tirages, ventes, photos vendues, chiffre d'affaires par devise, par année), filtre (nom de fichier, lieu, acheteur, format…), **Afficher toutes les photos tirées ou vendues** et **Afficher la photo**.
- **Traductions des descriptions** : ligne « Traduction : » dans la fiche (fr, en, de, es, it, pt, nl), **Traduire avec l'IA** (texte seul, aucune image envoyée au serveur de vision configuré), traduction modifiable et enregistrée avec « Enregistrer la fiche ». Les traductions corrigées à la main sont marquées et protégées ; une ligne d'information indique le modèle et si la traduction est périmée (description d'origine modifiée). Les descriptions d'origine ne changent jamais.
- **Traduire les descriptions** (Fichier › Traduire les descriptions…) : langue, portée (toute la base ou les photos affichées), case « Retraduire aussi les traductions corrigées à la main », nombre de descriptions à traduire ; tâche de fond avec Pause et Arrêter dans la fenêtre principale ; les photos dont la traduction est à jour sont passées. La recherche trouve aussi les mots des traductions.
- **Exports** : nouveaux attributs « Tirages et ventes » (groupe Divers) et « Traductions de la description » (groupe IA) pour le PDF, le CSV et le mini-site HTML.
- Base en version 21 (tables `print_records` et `description_translations`, sauvegarde automatique avant migration).

## 1.8.0

- **Recherche par couleur dominante** (Fichier › Chercher par couleur…) : une palette de 16 couleurs (rouge, orange, jaune, vert clair, vert, turquoise, bleu ciel, bleu, bleu nuit, violet, rose, marron, beige, blanc, gris, noir) dont un clic lance la recherche, ou un code #RRGGBB. Curseur « part minimale » de 5 à 60 % (15 % par défaut). Les photos où la couleur domine s'affichent dans la fenêtre principale, classées par part, avec un badge « NN % » ; les couleurs proches comptent aussi (distance perceptuelle CIELAB).
- **Couleurs dominantes locales, sans IA, sans connexion** : jusqu'à 6 couleurs par photo, avec leur part, mesurées sur l'image réduite (k-moyennes dans l'espace Lab) pendant l'indexation, avec l'empreinte visuelle. Base en version 20 (colonne `dominant_colors` de `photos`, sauvegarde automatique avant migration). Les photos indexées avant la 1.8 se complètent par **Calculer maintenant** dans la fenêtre de recherche ou dans celle des doublons. La fiche affiche une ligne « Couleurs : » de pastilles rondes (code et part au survol).
- **Frise chronologique** (Fichier › Frise chronologique…) : le nombre de photos par année (les années vides sont conservées), puis par mois et par jour en cliquant sur une barre ; un double-clic affiche les photos de la période dans la fenêtre principale, de la plus ancienne à la plus récente. Boutons « Niveau au-dessus », « Afficher la période » et « Sans date : N ». Dates de prise de vue, à l'heure de l'appareil. Lecture seule.
- **Textes de publication dans la fiche** : nouvelle section sous les éléments visibles, avec les trois textes modifiables, **Copier**, **Rédiger avec l'IA** (enregistrés avec « Enregistrer la fiche ») et **Plus d'options…** vers la fenêtre complète.
- **Intégration continue** : les demandes de fusion se construisent et se testent sur Windows seulement ; après la fusion dans `main`, Windows et macOS (le travail macOS ne bloque jamais), et les exécutions périmées sont annulées.

## 1.7.0

- **Textes de publication** (clic droit › Textes de publication…) : pour chaque photo, le modèle de vision local rédige une **légende** (1 à 2 phrases, sans mot-dièse), une **légende pour les réseaux** (2 à 4 phrases puis 5 à 10 mots-dièse, compteur jusqu'à 2 200 caractères) et un **texte alternatif** (250 caractères au plus). Il voit l'image, la description, les mots-clés, les personnes reconnues, la date et le lieu IPTC. Langue des textes au choix (français, English, Deutsch, Español, Italiano, Português, Nederlands) et zone de consignes, mémorisées ; rédaction pour la photo affichée ou pour toute la sélection (les photos déjà rédigées sont sautées, bouton Arrêter), Copier, navigation ◀ ▶. **Rien n'est enregistré sans validation** (Enregistrer) et **aucun fichier photo n'est écrit** : les textes sont gardés par langue dans la base, en version 19 (table `publish_texts`) ; vider un texte puis enregistrer le supprime.
- **Exports** : nouveau groupe d'attributs « Publication » (légende, légende pour les réseaux, texte alternatif) pour le CSV, le mini-site HTML et la planche-contact PDF, dans la langue de l'interface quand elle existe. Le mini-site utilise le texte alternatif enregistré comme attribut `alt` des images (le nom du fichier à défaut).
- **Ordre d'exposition** (Fichier › Séries et projets…, onglet Mes séries › Proposer un ordre…) : soit **Demander à l'IA** (texte seul : descriptions, mots-clés, dates et note de la série, pas les images ; 60 photos au plus ; ordre de commissaire avec explication de 3 à 6 phrases ; consignes mémorisées), soit **Transitions visuelles**, calculées sur l'ordinateur sans IA (chaque photo est suivie de la plus ressemblante parmi les restantes, d'après la signature visuelle de la recherche par image). L'ordre s'affiche en vignettes numérotées et n'est appliqué qu'avec « Appliquer cet ordre » ; « Rétablir l'ordre précédent » l'annule. Les exports suivent l'ordre de la série ; les photos ne sont jamais modifiées.

## 1.6.0

- **Mots-clés hiérarchiques** (Fichier › Mots-clés…) : un thésaurus en arborescence, alimenté par la ligne « Mots-clés » des descriptions, les mots-clés IPTC/XMP des fichiers (hiérarchie Lightroom `lr:hierarchicalSubject` comprise) et, sur demande, les catalogues Lightroom (lecture seule). Renommer, fusionner, ranger sous un autre mot-clé, créer, écarter ; les choix sont retenus aux mises à jour suivantes. Clic droit › Ajouter un mot-clé… ; mots-clés avec leur chemin dans la fiche ; la recherche par mot-clé inclut les sous-mots-clés ; les exports utilisent le thésaurus. Base en version 18 (tables `keywords`, `photo_keywords`, `keyword_aliases`). Rien n'est écrit dans les fichiers ni dans les catalogues.
- **Disques externes** : les photos d'un disque débranché ou d'un partage réseau absent sont marquées « Hors ligne » et restent consultables (fiche, vignette, aperçu de 1600 px gardé après l'indexation, affiché aussi en plein écran). « Introuvable » signale un fichier disparu alors que son disque est là.
- **Vérifier les fichiers** (Fichier › Vérifier les fichiers…) : photos en ligne, hors ligne par disque et introuvables ; recherche des fichiers déplacés (même nom, même taille, même SHA-256) dans les dossiers de photos ou un autre dossier, puis **Relier** après confirmation (fiches, mots-clés, visages et séries gardés) ; retrait des introuvables de l'index après confirmation ; préparation des aperçus hors ligne d'un disque branché. Aucun fichier n'est déplacé, renommé ni supprimé.

## 1.5.0

- **Séries et projets** (Fichier › Séries et projets…) : des photos choisies, dans l'ordre voulu, avec un nom et une note, pour une exposition, un livre ou un reportage. Clic droit › Ajouter à une série… ; quand une série est affichée : Retirer de la série, Avancer / Reculer dans la série. Les exports suivent l'ordre de la série. Supprimer une série ne touche jamais aux photos. Base en version 17 (tables `series` et `series_photos`).
- **Séances proposées** : regroupement local, sans IA, des photos d'une même sortie (même jour sans long écart, même lieu GPS), nommées d'après la date, le dossier ou les personnes reconnues. Rien n'est créé sans validation ; les photos déjà en série ne sont plus proposées.
- **Sauvegarde et transfert** (Fichier › Sauvegarde et transfert) : archive `.pdvarchive` (copie cohérente de la base et description de ses dossiers racine, sans les photos), jamais d'écrasement. Import avec remplacement des dossiers racine (Mac ↔ Windows, séparateurs compris) pour les photos, exclusions et catalogues Lightroom ; la base remplacée est d'abord sauvegardée (`.avant-import-….bak`), ou l'import crée une nouvelle base. Une archive d'une version plus récente est refusée.

## 1.4.0

- **Recherche par image** : clic droit sur une photo › **Photos semblables**, **Fichier › Chercher par image…** (photo de la base ou fichier extérieur) ou glisser-déposer d'une image sur la liste. Les 200 photos les plus semblables, avec leur ressemblance en %, selon un mode au choix : Ensemble, Composition, Lumière, Couleurs et ambiance, Sujet (descriptions de l'IA). Retour à toute la base par ✕ ou une nouvelle recherche.
- **Signature visuelle locale, sans IA** (159 valeurs : couleurs, plan 8 × 8, histogramme des tons, orientation et densité des contours), calculée avec l'empreinte des doublons pendant l'indexation. Base en version 16 (colonne `visual_signature`, sauvegarde automatique avant migration). Les photos déjà indexées se complètent par **Calculer maintenant** dans le bandeau ou dans la fenêtre des doublons.
- Une image extérieure est seulement lue : rien n'est copié ni ajouté à la base. Aucune connexion.
- **Base d'une version plus récente** : à partir de la 1.4, PhotoDeepView refuse d'ouvrir une base mise à jour par une version plus récente, avec un message clair, sans la modifier (avant, une ancienne version l'ouvrait sans rien dire).

## 1.3.0

- **Visionneuse plein écran et diaporama** : double-clic, Entrée ou clic droit › Afficher en plein écran ; clic droit › Lancer le diaporama ou Fichier › Diaporama. Parcourt la liste affichée à partir de la photo sélectionnée, photo d'origine réduite à la taille de l'écran (aperçu JPEG pour les RAW), informations (nom, date, appareil, description), touches ← → Espace I F Échap, durée réglable de 2 à 60 s et mémorisée. Lecture seule.
- **Statistiques** (Fichier › Statistiques…) : chiffres clés de la base (photos, taille, période, descriptions, analyses, GPS, Lightroom, chat, visages, exclusions) et répartitions par année, appareil, dossier, format, rendu et modèle d'IA. Lecture seule.
- **Rechercher une mise à jour** (Aide) : uniquement sur demande, une lecture de la liste publique des versions sur GitHub, sans aucune donnée personnelle ; propose d'ouvrir la page de la nouvelle version, ne télécharge ni n'installe rien. Les préversions ne sont proposées qu'à qui en utilise déjà une.
- Les repères « N&B » et « Viré » de la liste et le titre par défaut de la planche-contact suivent la langue de l'interface.

## 1.2.0

- **Interface en anglais** : tous les textes de l'interface et des messages existent en français et en anglais. **Paramètres › Interface › Langue de l'interface** : Langue du système (par défaut), Français ou English ; le changement s'applique au redémarrage. La langue des descriptions reste un réglage à part (au premier lancement, celle de l'interface) ; les descriptions existantes ne sont pas retraduites, la recherche bge-m3 comprend les deux langues. Les catégories des éléments visibles s'affichent dans la langue de l'interface. Un test vérifie que chaque texte a sa traduction.
- **Exports dans la langue de l'interface** : intitulés de la planche-contact, du CSV et du mini-site HTML, format des dates et des tailles. Le séparateur du CSV suit les réglages régionaux de l'ordinateur (« ; » en français, « , » en anglais).
- **Clic droit sur une photo** : **Afficher dans le dossier** (Finder ou Explorateur, fichier sélectionné) et **Ouvrir le fichier** (application par défaut, jusqu'à 10 photos à la fois), sur Mac et Windows.
- **Versions prêtes à l'emploi** sur la page [Releases](https://github.com/grmic/PhotoDeepView/releases) : un seul fichier `.exe` pour Windows 11 (x64) et une application `.app` pour Mac à puce Apple, fabriqués par GitHub Actions (`.github/workflows/release.yml`) après un auto-test (`PhotoDeepView --self-test` : Magick.NET, SQLite, PDF, visages). Non signées par un certificat payant : avertissement au premier lancement, expliqué dans la mise en route.
- **Documentation** : guide [Mise en route](docs/mise-en-route.md) pour les non-informaticiens (prérequis, installation, LM Studio, modèles, réglages, premier usage) ; documentation anglaise complète dans `docs/en` (getting started, user guide, installation, FAQ) avec captures en anglais.
- **Nouvelle icône** : un papillon blanc sur des fougères, photo de l'auteur, sur Mac (`.icns`, coins arrondis), Windows (`.ico` de l'exe et des fenêtres) et dans la fenêtre À propos. Aux petites tailles, la photo est recadrée sur le papillon. Générée par `packaging/icon/make-icons.py`. La photo et les icônes ne sont pas sous licence MIT : © Micg, tous droits réservés ([LICENSE-ICON](packaging/icon/LICENSE-ICON.md)).
- **Licence MIT** ([LICENSE](LICENSE), [traduction française indicative](LICENSE.fr.md)) avec exclusion de garantie et de responsabilité ; [composants tiers](THIRD-PARTY-NOTICES.md). Section **Soutenir mon travail** (contribution libre) dans le README, les guides et la fenêtre À propos.

## 1.1.0

- **Attributs d'export au choix** : planche-contact, CSV et mini-site HTML partagent une liste d'attributs à cocher et à ordonner (Fichier, Prise de vue, Lightroom, IA, Chat IA, Divers), avec préréglages Standard, Minimal, Complet et Lightroom. Le choix est mémorisé. Un attribut vide n'est pas affiché. Nouveaux attributs : emplacement dans Lightroom et niveau de correspondance, objectif, ouverture, vitesse, ISO, focale, sujet principal, mots-clés, réponses du chat enregistrées, note, collection.
- **Mini-site HTML** : dossier autonome lisible hors ligne (index.html en grille avec recherche, une page par photo, images réduites), sans aucune ressource externe ; jamais d'écrasement.
- Planche-contact : les lignes « Sujet principal » et « Mots-clés » ne sont plus mêlées à la description.

## 1.0.1

- **Export pendant l'indexation** : planche-contact, CSV et copie des photos fonctionnent pendant une indexation ou une analyse, avec leur propre bandeau (progression, Arrêter). Auparavant l'export ne démarrait pas tant qu'une tâche de fond tournait. Un test vérifie qu'un export complet se termine pendant que l'indexation attend le modèle.
- Une tâche de fond lancée pendant une autre affiche désormais un message au lieu de ne rien faire.

## 1.0.0

- **Documentation complète en français** : [installation](docs/installation.md) sur Mac et Windows (SDK .NET, LM Studio ou Ollama, mise à jour, application autonome, désinstallation), [guide utilisateur](docs/guide-utilisateur.md) couvrant chaque fonction avec captures d'écran, et [FAQ](docs/faq.md).
- Captures d'écran refaites avec une base de démonstration (outil `tools/PhotoDeepView.Screenshots`).

## 0.7.0

- **Liste ou grille** : boutons ☰ Liste / ▦ Grille et curseur de zoom (80 à 480 px) au-dessus des photos. En grille, vignettes, nom et étiquettes, description au survol. Sélection multiple, clic droit et clavier inchangés, défilement virtualisé, vignettes plus fines au-delà de 192 px. Mode et zoom mémorisés.
- **Planche-contact** : titre en premier champ de la fenêtre, prérempli et sélectionné ; description au choix (aucune, début, complète), complète par défaut, sur plusieurs pages si besoin ; la ligne « Sujet principal : » n'est plus imprimée.

## 0.6.1

- **Télémétrie d'ONNX Runtime coupée à la source** : la variable `ORT_DISABLE_TELEMETRY` est placée dans l'environnement natif dès le lancement (la 0.5 et la 0.6 mettaient encore des événements en file sur macOS et pouvaient les envoyer à Microsoft). Un test vérifie que la file ne grossit plus.
- **Doublons** : empreinte visuelle dans les deux sens (schéma v15) ; les ciels, mers et dégradés ne sont plus pris pour la même image, une image unie n'est jamais regroupée. Les anciennes empreintes sont recalculées. À netteté presque égale, la photo la plus lourde est suggérée.
- Captures d'écran du guide refaites (outil `tools/PhotoDeepView.Screenshots`, base de démonstration, sans écran).

## 0.6.0

- **Exporter** (Fichier › Exporter, ou clic droit) : planche-contact PDF, tableau CSV pour Excel/Numbers, copie des photos dans un dossier (jamais d'écrasement ni de déplacement, fichiers .xmp/.aae en option). Photos sélectionnées ou toute la liste affichée.
- Fermeture propre : quitter pendant une tâche l'arrête, puis la base est refermée et son journal (-wal) vidé.
- Aucune connexion sortante : télémétrie d'ONNX Runtime coupée, télémétrie des tests désactivée ; variables pour couper celle de la compilation dans le README.
- Dossier `bin` allégé (190 Mo au lieu de 1,3 Go) : seules les bibliothèques natives de la machine sont copiées.

## 0.5.0

- **Personnes** (Fichier › Personnes…) : les visages sont trouvés et comparés sur l'ordinateur, sans aucun envoi d'image. Les visages qui se ressemblent sont regroupés ; vous les nommez, confirmez ou refusez les suggestions, ignorez les inconnus. Rien n'est nommé sans vous.
- Recherche par nom, en recherche classique (« élodie plage ») et en langage naturel (« Élodie à la plage »). Les noms apparaissent dans la fiche.
- Option « Chercher les visages pendant l'indexation » (cochée par défaut) et bouton pour les photos indexées avant cette version. Schéma de base v14.

## 0.4.0

- **Doublons et photos similaires** (Fichier › Doublons et photos similaires…) : fichiers identiques, même image dans plusieurs fichiers (export, autre taille, retouche légère) et rafales. La photo la plus nette (ou la fiche la plus complète) est suggérée. Retirer les autres de l'index après confirmation ; aucun fichier n'est jamais supprimé.
- Empreinte visuelle calculée en local pendant l'indexation (schéma v13) ; bouton pour la calculer sur les photos indexées avant cette version.

## 0.3.0

- **Collections intelligentes** : la recherche affichée s'enregistre sous un nom (texte, langage naturel ou non, précision) et se refait à chaque ouverture, avec les photos indexées depuis. Chaque base a ses collections (schéma v12).
- **Surveillance des dossiers** (désactivée par défaut) : les photos ajoutées ou modifiées dans les dossiers de la liste sont indexées automatiquement, quelques secondes après la fin de la copie ; jamais de suppression dans la base.

## 0.2.0

- **Plusieurs dossiers de photos** : liste de dossiers à indexer, chacun avec son option « sous-dossiers » ; dossier introuvable signalé et ignoré ; une photo présente dans deux dossiers n'est traitée qu'une fois.
- **Serveurs d'IA supplémentaires** sur le réseau local (Paramètres › Modèle d'IA) : l'indexation, l'analyse détaillée et les nouvelles descriptions se répartissent entre les serveurs, en parallèle. Bouton « Tester » pour chaque serveur.
- **Pause automatique** des tâches de fond pendant une recherche en langage naturel ou une question au chat, avec reprise automatique ; le bandeau l'indique.
- Depuis la 0.1 : recherche classique en temps réel sur une partie du nom de fichier ; analyse détaillée du contenu (inventaire des éléments visibles) ; tâches de fond qui ne s'arrêtent que sur Pause ou Arrêter ; réponse courte et structurée du modèle pour l'analyse.

## 0.1.0

Première version : indexation (métadonnées, description par un modèle d'IA local, couleur ou noir et blanc, catalogues Lightroom), fiche modifiable, chat, recherche par mots-clés et en langage naturel.
