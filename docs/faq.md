# Questions fréquentes

*Version 2.13.0. Voir aussi la [mise en route](mise-en-route.md), le [guide utilisateur](guide-utilisateur.md) et l'[installation](installation.md). English version: [FAQ](en/faq.md).*

## Installation et langue

**Faut-il installer .NET ou Git ?**
Non, avec la version prête à l'emploi de la page [Releases](https://github.com/grmic/PhotoDeepView/releases) : téléchargez, ouvrez, c'est tout. Voir la [mise en route](mise-en-route.md). .NET et Git ne servent que pour l'installation depuis le code source.

**macOS ou Windows affiche un avertissement au premier lancement.**
Les versions publiées ne sont pas signées par un certificat payant. Sur Mac, ouvrez **Réglages Système › Confidentialité et sécurité** et cliquez sur **Ouvrir quand même** en bas de la page. Sur Windows, cliquez sur **Informations complémentaires** puis **Exécuter quand même**. Détails dans la [mise en route](mise-en-route.md#sur-mac-autoriser-lapplication-au-premier-lancement).

**Comment passer l'interface en anglais (ou en français) ?**
**Paramètres › Interface › Langue de l'interface**, puis redémarrez PhotoDeepView. Par défaut, elle suit la langue de l'ordinateur. La langue des descriptions se règle à part, dans **Paramètres › Modèle d'IA**.

**Les descriptions déjà écrites sont-elles traduites quand je change de langue ?**
Non. Pour les refaire dans l'autre langue, sélectionnez les photos, clic droit › **Analyse par l'IA › Description…**. La recherche en langage naturel avec bge-m3 comprend les deux langues, donc ce n'est pas nécessaire pour chercher.

## Sauvegarde et fichiers

**J'ai supprimé des photos de l'index par erreur.**
Elles sont dans **Fichier › Corbeille…** pendant 30 jours, avec toute leur fiche : **Restaurer** les remet telles qu'elles étaient ([guide](guide-utilisateur.md#la-corbeille)). Les fichiers photo, eux, ne sont jamais supprimés.

**Si je dois reconstruire la base, est-ce que je perds mes corrections et les noms des personnes ?**
Non. Votre travail humain (noms, corrections, séries, mots-clés, tirages, collections…) est sauvegardé automatiquement chaque jour où il change, dans un fichier JSON lié aux photos par l'empreinte de leur contenu. **Fichier › Sauvegarde et transfert › Travail humain…** le réapplique sur la nouvelle base, après un aperçu ([guide](guide-utilisateur.md#sauvegarde-du-travail-humain)).

**Une photo est marquée « Disque hors ligne » ou « Introuvable ».**
« Disque hors ligne » : son disque n'est pas branché, rien n'est perdu. « Introuvable » : le disque est là mais le fichier n'est plus à son chemin ; **Fichier › Vérifier les fichiers…** le cherche par nom, taille et contenu, et le relie à son nouvel emplacement ([guide](guide-utilisateur.md#8-septies-disques-externes-et-fichiers-introuvables)).

## Confidentialité et sécurité

**Mes photos partent-elles sur Internet ?**
Non. Avec le modèle intégré, les photos ne quittent pas l'ordinateur. Avec LM Studio ou Ollama, les images ne sont envoyées qu'à ce serveur, sur votre ordinateur ou votre réseau local. Les visages, les doublons et les couleurs sont analysés sur l'ordinateur même, sans modèle d'IA.

**PhotoDeepView se connecte-t-il à Internet ?**
Jamais de lui-même. À part vos serveurs d'IA et les sites web que vous indexez, il ne se connecte que si vous le demandez : **Aide › Rechercher une mise à jour…** (lecture de la liste publique des versions sur GitHub) et le téléchargement d'un modèle intégré depuis Hugging Face. Aucune information sur vous ni sur vos photos n'est envoyée.

**Comment mettre à jour PhotoDeepView ?**
**Aide › Rechercher une mise à jour…** indique s'il existe une version plus récente et ouvre sa page. Téléchargez-la et remplacez l'ancienne application : vos bases et vos réglages sont gardés.

**PhotoDeepView peut-il abîmer mes photos ou mes catalogues Lightroom ?**
Non. Il lit les photos et les catalogues sans jamais y écrire. Il ne déplace, ne renomme et ne supprime aucun fichier. « Supprimer » et « Retirer de l'index » n'effacent que des fiches de sa propre base. L'export copie les photos sans jamais remplacer un fichier existant.

**Et si j'ouvre par erreur un catalogue Lightroom comme base ?**
PhotoDeepView reconnaît ses propres bases et refuse d'ouvrir tout autre fichier SQLite, avant d'y écrire quoi que ce soit.

**Mes ventes et les noms de mes clients sont-ils envoyés quelque part ?**
Non. Les tirages et les ventes (acheteurs, prix, lieux) restent dans la base, sur votre ordinateur. Ils ne sont écrits ni dans les photos ni ailleurs. À l'export, les prix et les acheteurs ne sortent que si vous cochez exprès l'attribut « Prix et acheteurs des ventes (confidentiel) ».

**La traduction envoie-t-elle mes photos ?**
Non. Seul le texte de la description est donné au modèle d'IA que vous avez configuré (modèle intégré, ou serveur sur votre ordinateur ou votre réseau local) ; aucune image n'est transmise. Les descriptions d'origine ne changent jamais.

**Les noms que je donne aux visages sont-ils partagés ?**
Non. Ils restent dans votre base. Ils ne sont écrits ni dans les photos ni dans Lightroom.

## Modèles d'IA

**Ai-je encore besoin de LM Studio ?**
Non. PhotoDeepView peut faire tourner lui-même un modèle : **Fichier › Modèles d'IA intégrés…** ([guide](guide-utilisateur.md#1-bis-les-modèles-dia-intégrés)). LM Studio, Ollama et les serveurs du réseau fonctionnent toujours, si vous les préférez.

**Quel modèle choisir ?**
Avec le modèle intégré, suivez le conseil de la fenêtre des modèles : Qwen3-VL 2B (le plus rapide, avec plus d'erreurs de détail), 4B (bon équilibre) ou 8B (le plus juste). Avec un serveur, un modèle vision de 7 à 8 milliards de paramètres donne de bonnes descriptions en français : Qwen3-VL 8B (LM Studio) ou Qwen2.5-VL 7B (Ollama). Pour la recherche en langage naturel, prenez bge-m3 (en version GGUF dans LM Studio).

**L'indexation avec l'IA est longue : comment aller plus vite ?**
- Gardez le mode **Passe rapide, puis l'IA** (à côté de « Décrire avec l'IA ») : les photos sont cherchables en quelques minutes, et l'IA décrit ensuite en arrière-plan.
- Choisissez une image plus petite (**Image envoyée :** à côté du bouton d'indexation, par exemple 1024 px au lieu de 1536 px). C'est plus rapide, avec un peu moins de détails.
- Ajoutez un deuxième ordinateur du réseau comme serveur supplémentaire (Paramètres › Modèle d'IA). Les photos sont alors réparties entre les serveurs.
- Laissez l'analyse détaillée du contenu désactivée pendant l'indexation, car elle double le temps. Vous pourrez la lancer plus tard.
- Comparez vos modèles et serveurs dans **Fichier › Performances des modèles…** pour garder le plus rapide.
- Lancez la description la nuit avec **Fichier › Décrire les photos sans description**.

**L'indexation s'arrête-t-elle quand je fais une recherche ?**
Elle se met en pause le temps de la recherche ou de la réponse du chat, puis reprend seule. Seuls les boutons **Pause** et **Arrêter** l'arrêtent vraiment.

**Pourquoi l'analyse détaillée ne nommait-elle pas les seins ou le sexe ?**
Avant la version 1.9.3, le prompt par défaut ne demandait pas assez nettement de nommer les parties du corps visibles, et le modèle les omettait souvent. Depuis la 1.9.3, il explique le contexte (catalogue privé d'un photographe, nus artistiques d'adultes, usage limité à la recherche) et demande de nommer précisément seins, tétons, fesses, pubis et sexe, et d'indiquer « nu intégral » ou « nu partiel ». Certains modèles restent parfois réticents : un autre modèle vision peut aider (Paramètres › Modèle d'IA). Le prompt se règle dans **Paramètres › Prompts**, bloc « Consigne de l'analyse détaillée (éléments visibles) ». Pour refaire l'analyse de photos déjà analysées, sélectionnez-les, faites un clic droit, puis **Analyse par l'IA › Contenu détaillé…** (la commande sur toute la base ne traite que les photos pas encore analysées).

**J'ai changé de modèle d'IA : faut-il tout redécrire ?**
Non. Pour refaire seulement quelques photos, clic droit › **Analyse par l'IA** : vous choisissez le modèle, et **Revenir à la version précédente…** annule si le résultat vous plaît moins. **Fichier › Comparer les descriptions entre modèles…** fait rédiger par le nouveau modèle des **propositions**, sans rien remplacer, puis montre l'ancienne et la nouvelle description côte à côte, différences en couleur. Vous prenez les nouvelles une par une ou par lot ; les fiches corrigées à la main ne sont jamais remplacées par lot, et **Revenir en arrière** annule le dernier lot ([guide](guide-utilisateur.md#comparer-les-descriptions-entre-modèles)).

**Le modèle a mal décrit une photo.**
Corrigez la description dans la fiche et cliquez sur **Enregistrer la fiche**. Une fiche modifiée à la main n'est jamais remplacée par l'IA sans votre accord, même si vous relancez une description.

**Comment comparer la vitesse de mes modèles ou de mes serveurs ?**
**Fichier › Performances des modèles…** affiche la durée des réponses de chaque modèle sur chaque serveur, mesurée pendant vos indexations. Pour comparer à armes égales, lancez un **test de vitesse** : les serveurs cochés décrivent les mêmes photos, sans rien enregistrer dans les fiches. N'indexez pas en même temps ([guide](guide-utilisateur.md#9-bis-performances-des-modèles)).

## Recherche

**Quelle différence entre la recherche classique et le langage naturel ?**
La recherche classique trouve les mots tapés, ou une partie d'entre eux, dans le nom du fichier, le chemin, l'appareil, la description, les éléments visibles et les noms des personnes. Le langage naturel cherche par le sens : « une femme qui danse dans une salle lumineuse » trouve aussi « danseuse en mouvement ».

**Trop de résultats, ou pas assez ?**
En langage naturel, réglez le curseur de précision sous le champ de recherche. Les crans vont de **Large** à **Validée par l'IA**.

**Comment retrouver une personne ?**
Nommez-la d'abord dans **Fichier › Personnes…**. Tapez ensuite son nom, seul ou avec d'autres mots : « Élodie plage » ou « Élodie à la plage ».

**Comment retrouver des photos qui ressemblent à une autre ?**
Clic droit sur la photo › **Photos semblables**, ou **Fichier › Chercher par image…**, ou glissez une image sur la liste. Choisissez ensuite ce qui compte : ensemble, composition, lumière, couleurs et ambiance, ou sujet. Le calcul se fait sur l'ordinateur, sans IA ni connexion ([guide, section 3 ter](guide-utilisateur.md#3-ter-rechercher-par-image)).

**La recherche par image ne propose pas certaines photos.**
Elles ont été indexées avant la version 1.4 et n'ont pas encore de signature visuelle : cliquez sur **Calculer maintenant** dans le bandeau violet.

**Comment retrouver des photos d'une couleur donnée (du bleu, des tons d'automne) ?**
**Fichier › Chercher par couleur…** : cliquez sur une pastille de la palette, ou tapez un code #RRGGBB. Les photos où cette couleur domine s'affichent dans la fenêtre principale, avec la part de l'image qu'elle occupe. Le calcul se fait sur l'ordinateur, sans IA ni connexion ([guide, section 3 quater](guide-utilisateur.md#3-quater-rechercher-par-couleur)).

**Pourquoi la recherche par couleur ne trouve-t-elle pas mes photos plus anciennes ?**
Elles ont été indexées avant la version 1.8 et n'ont pas encore leurs couleurs dominantes : ouvrez **Fichier › Chercher par couleur…** et cliquez sur **Calculer maintenant**.

**Comment voir combien de photos j'ai par année, ou parcourir mes photos par date ?**
**Fichier › Frise chronologique…** : un graphique par année ; cliquez sur une barre pour voir les mois, puis les jours, et double-cliquez pour afficher les photos de la période dans la fenêtre principale ([guide, section 3 quinquies](guide-utilisateur.md#3-quinquies-frise-chronologique)).

**Comment chercher par appareil, objectif, focale ou ouverture ?**
Avec le bouton **Recherche avancée** au-dessus de la liste, ou directement dans le champ de recherche : `85mm f/1.8`, `ISO 3200+`, `1/1000 s`, `format portrait`. Ces critères s'ajoutent à la recherche classique comme au langage naturel ([guide](guide-utilisateur.md#recherche-avancée)).

**Comment faire une recherche précise, par exemple « Marie, 4 étoiles, pas au mariage » ?**
Commencez la recherche par `?` : `? personne:Marie et note>=4 pas motclé:mariage`. C'est le **langage de filtres** : des conditions sur la note, les personnes, l'appareil, l'objectif, les dates, les dossiers, l'état des fichiers…, combinées avec `et`, `ou`, `pas` et des parenthèses, et un tri (`tri:date-`). Le bouton **?** dans le champ ouvre l'aide avec des exemples, et une liste propose les champs et les valeurs pendant la saisie ([guide](guide-utilisateur.md#langage-de-filtres)).

**Puis-je garder mes requêtes ?**
Oui : bouton **★** › **Enregistrer la requête affichée…**. Une requête enregistrée se relance, devient une collection intelligente ou un critère des priorités de l'IA, et fait partie de la sauvegarde du travail humain. Elle s'affiche dans la langue de l'interface.

**Une requête de filtres peut-elle abîmer ma base ?**
Non. Elle est vérifiée entièrement avant d'être exécutée (seuls les champs et mots connus sont acceptés), ses valeurs ne sont jamais mélangées à une commande, et elle s'exécute en lecture seule, avec une limite de temps et de taille. Il n'y a pas de mode SQL.

**Puis-je faire décrire d'abord les photos de 2026, ou d'un dossier ?**
Oui : **Priorités de l'IA…**, à côté du bouton d'indexation. Ajoutez des critères (année, dossier, note, catalogue Lightroom, série, personnes, type de fichier…), dans l'ordre voulu, et choisissez de continuer ensuite avec les autres photos ou de s'arrêter ([guide](guide-utilisateur.md#priorités-de-la-description-par-lia)).

## Doublons et personnes

**PhotoDeepView supprime-t-il les doublons ?**
Non. Il les montre et suggère la meilleure photo de chaque groupe. « Retirer les autres de l'index » ne fait que les sortir de la base. Pour supprimer un fichier, faites-le vous-même dans le Finder, l'Explorateur ou Lightroom.

**Des photos ne sont pas comparées dans la fenêtre des doublons.**
Elles ont été indexées avant que l'empreinte visuelle n'existe ou ne soit améliorée (version 0.6.1). Cliquez sur **Calculer les empreintes manquantes**.

**Un visage est rangé dans le mauvais groupe.**
Faites un clic droit sur le visage, puis choisissez **Ignorer ce visage** ou **Nommer ce visage…**. Si le visage est déjà nommé, choisissez **Ce n'est pas cette personne**.

**Puis-je utiliser la reconnaissance des visages dans un cadre professionnel ?**
Les modèles de visages (InsightFace) sont publiés pour un usage non commercial. Ils conviennent à une photothèque personnelle. Pour un usage commercial, désactivez l'option dans Paramètres › Modèle d'IA.

## Bases et fichiers

**Comment retrouver une photo dans le Finder ou l'Explorateur ?**
Clic droit sur la photo › **Afficher dans le dossier** : le dossier s'ouvre avec le fichier sélectionné. **Ouvrir le fichier** l'ouvre dans votre application photo habituelle.

**Où sont mes données ?**
- Sur Mac : `~/Library/Application Support/PhotoDeepView/`.
- Sur Windows : `%LOCALAPPDATA%\PhotoDeepView\`.

Les bases créées avec **Fichier › Nouvelle base…** sont là où vous les avez enregistrées.

**Comment sauvegarder ma base ?**
**Fichier › Sauvegarde et transfert › Exporter une archive de la base…**, même pendant que l'application tourne ([guide](guide-utilisateur.md#sauvegarder-et-transférer-la-base)). Vous pouvez aussi quitter PhotoDeepView, puis copier le fichier `.db`. PhotoDeepView le referme proprement en quittant, même pendant une tâche. Évitez de laisser la base dans un dossier synchronisé (kDrive, Dropbox, iCloud) pendant que l'application tourne : la synchronisation pourrait copier un fichier en cours d'écriture.

**Une ou plusieurs bases ?**
Une seule base suffit pour toute une photothèque, même avec plusieurs dossiers. Des bases séparées servent à cloisonner, par exemple une par disque externe ou par projet.

**J'ai déplacé mes photos.**
Si tout un dossier ou un disque a changé de chemin, **Fichier › Sauvegarde et transfert › Emplacements des photos…** : indiquez le nouveau dossier de chaque ancien, vérifiez l'**Aperçu** (photos et catalogues retrouvés, conflits), puis **Appliquer** ([guide](guide-utilisateur.md#emplacements-des-photos)). Pour des fichiers isolés, **Fichier › Vérifier les fichiers…**, puis **Chercher dans un autre dossier…** : les photos retrouvées (même nom, taille et date, même image, ou même contenu) sont reliées à leur nouveau chemin, avec leurs fiches, descriptions, mots-clés et visages ([guide](guide-utilisateur.md#8-septies-disques-externes-et-fichiers-introuvables)). Pensez aussi à ajouter le nouveau dossier dans les dossiers de photos.

**Mes photos sont sur un disque externe.**
Quand le disque est débranché, ses photos restent consultables (fiche, vignette, aperçu) et sont marquées **Hors ligne**. Les aperçus sont préparés après chaque indexation ; **Fichier › Vérifier les fichiers… › Préparer la consultation hors ligne** les calcule tout de suite.

**Comment ranger mes mots-clés ?**
**Fichier › Mots-clés…** : renommer, fusionner, ranger sous un autre mot-clé, écarter. Les mots-clés de Lightroom, hiérarchie comprise, peuvent être repris. Seule la base change : ni les fichiers, ni les catalogues.

**« Cette base vient d'une version plus récente de PhotoDeepView ».**
La base a été mise à jour par une version plus récente (par exemple sur un autre ordinateur). Elle n'a pas été ouverte ni modifiée : mettez PhotoDeepView à jour (**Aide › Rechercher une mise à jour…**).

**Comment confier ma base à quelqu'un sans révéler les noms, les lieux ou mes dossiers ?**
**Fichier › Sauvegarde et transfert › Exporter une archive à partager…** : les noms des personnes deviennent « Personne 1 »…, les visages perdent leurs empreintes, le GPS, les lieux, les numéros de série, l'auteur et les acheteurs sont retirés, les dossiers sont masqués. Des aperçus sans métadonnées permettent de voir les photos, et l'archive est chiffrée en AES-256 par un mot de passe à transmettre à part. Votre base n'est pas modifiée ([guide](guide-utilisateur.md#partager-une-archive-anonymisée-et-chiffrée)).

**J'ai oublié le mot de passe d'une archive chiffrée.**
Il n'existe aucun moyen de l'ouvrir sans lui : c'est le principe du chiffrement. Refaites une archive depuis la base d'origine.

**Passer ma base du Mac au PC (ou l'inverse) ?**
Sur le premier ordinateur, **Exporter une archive de la base…** ; copiez l'archive et les photos sur le second, puis **Importer une archive…** en indiquant où sont les photos : les chemins sont adaptés à l'autre système. N'utilisez pas le même fichier `.db` en même temps sur deux ordinateurs. Pour les catalogues Lightroom créés sur l'autre système, il existe des correspondances de disques (guide, section 6).

**Comment préparer une exposition ou un livre ?**
Créez une série (**Fichier › Séries et projets…**, ou clic droit › **Ajouter à une série…**), rangez les photos dans l'ordre voulu, puis exportez-la. L'onglet **Séances proposées** regroupe les photos d'une même sortie pour démarrer plus vite. Pour l'ordre d'accrochage, **Proposer un ordre…** (onglet Mes séries) le suggère, soit par l'IA (à partir des textes seulement), soit par transitions visuelles calculées sur l'ordinateur ; rien n'est appliqué avant « Appliquer cet ordre ».

## Export

**Comment obtenir une légende ou un texte alternatif pour Instagram ou un site web ?**
Sélectionnez les photos, puis clic droit › **Textes de publication…**. Le modèle local rédige une légende, une légende pour les réseaux (avec mots-dièse) et un texte alternatif, dans la langue de votre choix ; relisez, corrigez, puis **Enregistrer**. Rien n'est écrit dans vos fichiers. Les textes enregistrés peuvent être exportés (CSV, mini-site, planche-contact) et le mini-site s'en sert comme texte alternatif des images.

**Comment choisir l'ordre des photos pour une exposition ?**
Mettez-les dans une série, puis **Fichier › Séries et projets…**, onglet **Mes séries** › **Proposer un ordre…**. Choisissez **Demander à l'IA** ou **Transitions visuelles**, regardez l'ordre proposé, puis **Appliquer cet ordre** (ou **Rétablir l'ordre précédent** pour l'annuler).

**Comment imprimer des photos ?**
**Fichier › Imprimer…** (Cmd+P / Ctrl+P) prépare une planche-contact PDF des photos sélectionnées ou de la liste, puis l'ouvre dans le lecteur PDF de votre système : choisissez l'imprimante là-bas ([guide](guide-utilisateur.md#imprimer)).

**La planche-contact n'a pas le bon titre.**
Le titre est le premier champ de la fenêtre d'export. Il est prérempli avec la collection ou la recherche en cours : tapez simplement le vôtre.

**Le tableau CSV s'ouvre mal dans Excel.**
Le séparateur suit les réglages régionaux de l'ordinateur (le point-virgule en français, la virgule en anglais) et le fichier est en UTF-8. Si le CSV est ouvert sur un ordinateur réglé autrement, passez par **Données › À partir d'un fichier texte/CSV** dans Excel et choisissez le bon séparateur.

**Comment ajouter l'emplacement Lightroom ou les réponses du chat à l'export ?**
Cochez-les dans la liste **Attributs à inclure** de la fenêtre d'export (ou choisissez le préréglage **Lightroom**). Le choix est mémorisé pour les exports suivants.

**Le mini-site HTML envoie-t-il quelque chose sur Internet ?**
Non. Les pages n'utilisent que les fichiers du dossier créé ; une règle de sécurité intégrée interdit au navigateur de charger quoi que ce soit d'Internet.

## En cas de problème

**L'application affiche une erreur inattendue.**
Le détail est noté dans le journal des erreurs : **Aide › Journal des erreurs…** ouvre le dossier `logs` (un fichier par jour, gardé 14 jours). Joignez le fichier du jour à votre signalement ; il contient les chemins de vos photos, mais aucune clé d'API.

**La recherche en langage naturel est indisponible.**
Ouvrez **Paramètres › Recherche** et cliquez sur **Tester** : le message indique ce qui manque, par exemple un serveur arrêté ou un modèle non téléchargé. La recherche classique marche en attendant.

## Licence et soutien

**PhotoDeepView est-il gratuit ?**
Oui. C'est un logiciel libre sous [licence MIT](../LICENSE.fr.md) : vous pouvez l'utiliser, le copier et le modifier librement. Il est fourni « en l'état », sans aucune garantie : vous l'utilisez sous votre propre responsabilité.

**Comment soutenir l'auteur ?**
Par une contribution libre, du montant de votre choix : voir [Soutenir mon travail](soutenir.md).
