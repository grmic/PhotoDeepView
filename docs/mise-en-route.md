# Mise en route

*Pour démarrer avec PhotoDeepView sans être informaticien. La première fois, l'essentiel du temps passe à télécharger les modèles d'IA. English version: [Getting started](en/getting-started.md).*

PhotoDeepView range vos photos dans une base où vous pouvez les retrouver en tapant ce que vous cherchez (« une femme aux cheveux roux, de dos »). Pour comprendre le contenu des images, il s'appuie sur une **intelligence artificielle (IA) qui tourne sur votre ordinateur** : vos photos ne partent jamais sur Internet.

Deux chemins sont possibles :

- **Le plus simple : le modèle intégré.** Un seul logiciel à installer, PhotoDeepView. Il télécharge le modèle d'IA quand vous le lui demandez et le fait tourner lui-même. Suivez les sections 1, 2, 2 bis et 5.
- **Avec LM Studio**, un logiciel gratuit qui fait tourner les modèles d'IA. PhotoDeepView lui envoie les photos et LM Studio lui répond. Suivez les sections 1 à 5, sans la 2 bis.

Dans les deux cas, il y a **deux modèles d'IA** :

- un **modèle de vision**, qui regarde chaque photo et la décrit en quelques phrases (**Qwen3-VL**, de 1,6 à 6 Go selon la version) ;
- un **modèle d'embeddings**, qui permet de chercher avec vos propres mots (**bge-m3**, de 0,6 à 1 Go).

## 1. Ce qu'il vous faut (prérequis)

| | Mac | PC Windows |
|---|---|---|
| **Ordinateur** | Mac à puce Apple (M1, M2, M3, M4 ou M5). Les Mac à processeur Intel ne sont pas pris en charge. | PC 64 bits (processeur Intel ou AMD récent) |
| **Système** | macOS 14 (Sonoma) ou plus récent | Windows 11 (Windows 10 64 bits fonctionne aussi) |
| **Mémoire (RAM)** | 16 Go conseillés. Avec 8 Go, prenez un modèle de vision plus petit (voir plus bas). | 16 Go conseillés |
| **Carte graphique** | rien de plus : la puce Apple suffit | une carte graphique avec au moins 6 Go de mémoire (NVIDIA de préférence) rend l'IA beaucoup plus rapide. Sans elle, ça marche, mais lentement. |
| **Espace disque libre** | 15 Go avec LM Studio (modèles d'IA, base et vignettes). Le modèle intégré demande de 1,6 à 5,8 Go, plus 0,6 Go pour la recherche. | idem |
| **Internet** | seulement pour les téléchargements de cette page | idem |

**Où savoir ce que j'ai ?**
- Sur Mac : menu  › **À propos de ce Mac**. La ligne « Puce » doit commencer par « Apple M ». La version de macOS et la mémoire sont affichées juste à côté.
- Sur Windows : **Paramètres › Système › Informations système**. « Type du système » doit indiquer « 64 bits ». La mémoire est la ligne « Mémoire RAM installée ».

**Combien de temps pour décrire mes photos ?** Avec LM Studio, sur un Mac M1 à M5 ou un PC équipé d'une bonne carte graphique, comptez **5 à 20 secondes par photo**. 1 000 photos prennent donc quelques heures : lancez l'indexation le soir et laissez l'ordinateur allumé. Vous pouvez utiliser PhotoDeepView pendant ce temps. Avec le modèle intégré, le bouton **Tester** de la fenêtre des modèles donne le temps sur votre ordinateur.

## 2. Installer PhotoDeepView

1. Ouvrez la page des versions : **[github.com/grmic/PhotoDeepView/releases](https://github.com/grmic/PhotoDeepView/releases)**.
2. Dans la version la plus récente, rubrique **Assets**, téléchargez :
   - sur **Windows** : le fichier `PhotoDeepView-…-Windows-x64.exe` ;
   - sur **Mac** : le fichier `PhotoDeepView-…-macOS-AppleSilicon.zip`.

### Sur Windows (autoriser le logiciel au premier lancement)

1. Rangez le fichier `.exe` où vous voulez, par exemple dans **Documents**. Il n'y a rien à installer : c'est le logiciel complet.
2. Double-cliquez dessus. La première fois, Windows affiche « **Windows a protégé votre ordinateur** » : PhotoDeepView n'est pas encore signé par un certificat payant. Cliquez sur **Informations complémentaires**, puis sur **Exécuter quand même**.
   - Si le bouton **Exécuter quand même** n'apparaît pas : faites un clic droit sur le fichier › **Propriétés**, cochez **Débloquer** en bas de l'onglet Général, puis **OK**, et relancez-le.
3. Le premier démarrage prend une dizaine de secondes, le temps de préparer le logiciel. Les suivants sont plus rapides.

### Sur Mac (autoriser l'application au premier lancement)

PhotoDeepView fonctionne uniquement sur les Mac à **puce Apple** (M1 à M5), avec macOS 14 Sonoma ou plus récent. Il ne s'ouvre pas sur un Mac à processeur Intel.

1. Double-cliquez sur le fichier `.zip` : il donne **PhotoDeepView**. Glissez-le dans le dossier **Applications**.
2. Double-cliquez sur PhotoDeepView. La première fois, macOS refuse de l'ouvrir, car l'application ne vient pas de l'App Store et n'est pas encore validée par Apple. Cliquez sur **Terminé** (ou **OK**).
3. Ouvrez **Réglages Système › Confidentialité et sécurité**. Tout en bas, un message parle de PhotoDeepView : cliquez sur **Ouvrir quand même**, puis confirmez avec votre mot de passe.
4. Les fois suivantes, PhotoDeepView s'ouvre normalement.

Depuis macOS 15 Sequoia, le clic droit › **Ouvrir** ne suffit plus : il faut passer par **Réglages Système › Confidentialité et sécurité**, comme à l'étape 3. Le bouton **Ouvrir quand même** n'y reste affiché qu'environ une heure après la tentative d'ouverture : si vous ne le voyez pas, refaites l'étape 2.

**En secours**, si le bouton n'apparaît toujours pas : ouvrez l'application **Terminal** (dans Applications › Utilitaires), collez la ligne suivante, puis appuyez sur Entrée. Elle retire la marque « téléchargé d'Internet » de PhotoDeepView seulement :

```bash
xattr -dr com.apple.quarantine /Applications/PhotoDeepView.app
```

PhotoDeepView s'affiche en français si votre ordinateur est en français, sinon en anglais. Vous pouvez changer de langue dans **Paramètres › Interface**.

## 2 bis. Le plus simple : le modèle intégré

1. Au premier lancement, la fenêtre **Modèles d'IA intégrés** s'ouvre d'elle-même. Sinon, choisissez **Fichier › Modèles d'IA intégrés…**.
2. La fenêtre examine votre ordinateur et indique le modèle conseillé. Sur ce modèle, cliquez sur **Télécharger et utiliser**. Rien n'est téléchargé sans ce clic.
3. Pour chercher avec vos propres mots, faites de même avec **bge-m3**.
4. Attendez la fin du téléchargement. Vous pouvez fermer la fenêtre, mais laissez PhotoDeepView ouvert. Un téléchargement interrompu reprend où il en était.
5. Cliquez sur **Tester** pour voir le temps nécessaire par photo, puis passez à la [section 5](#5-première-utilisation).

![Modèles d'IA intégrés](images/modeles-integres.png)

Sans carte graphique rapide, le modèle intégré est très lent (plus d'une minute par photo sur une machine d'essai) : réservez-le à une petite photothèque. Plus de détails dans le [guide](guide-utilisateur.md#1-bis-les-modèles-dia-intégrés).

## 3. Installer LM Studio et les modèles d'IA

*Les sections 3 et 4 concernent seulement le chemin avec LM Studio.*

1. Téléchargez **LM Studio** sur **[lmstudio.ai](https://lmstudio.ai)** (bouton de téléchargement pour Mac ou Windows) et installez-le comme n'importe quel logiciel. Il est gratuit.
2. Ouvrez LM Studio. S'il propose de télécharger un premier modèle ou de suivre une présentation, vous pouvez passer cette étape.
3. **Le modèle de vision.** Cliquez sur l'icône de recherche (loupe, « Discover ») à gauche. Tapez `qwen3-vl-8b` et choisissez **Qwen3-VL 8B** (auteur `qwen`). Cliquez sur **Download**.
   - Sur Mac, LM Studio propose souvent une version **MLX** : elle est plus rapide sur puce Apple, prenez-la.
   - Avec seulement 8 Go de mémoire, prenez plutôt **Qwen3-VL 4B**.
4. **Le modèle d'embeddings.** Toujours dans la recherche, tapez `bge-m3`. Choisissez une version **GGUF** (par exemple `text-embedding-bge-m3` ou `bge-m3-GGUF`) et cliquez sur **Download**. Attention : la version MLX de bge-m3 ne fonctionne pas pour la recherche.
5. **Démarrer le serveur.** Cliquez sur l'onglet **Developer** (icône `>_`, à gauche). En haut, activez l'interrupteur **Status: Running** (ou « Start Server »). LM Studio indique une adresse de la forme `http://localhost:1234` : c'est elle que PhotoDeepView utilisera.
6. Chargez le modèle de vision : bouton **Select a model to load** en haut, puis **Qwen3-VL 8B**. Le modèle d'embeddings n'a pas besoin d'être chargé à la main : PhotoDeepView le demande lui-même à LM Studio quand il en a besoin.

**À retenir :** si vous avez choisi LM Studio, il doit être ouvert, avec le serveur démarré, chaque fois que vous voulez que PhotoDeepView décrive des photos ou cherche avec vos mots. Le reste (parcourir, fiches, doublons, visages, export) fonctionne sans lui. Le modèle intégré n'a pas cette contrainte.

*Vous préférez Ollama ? C'est aussi possible : voir [Installer PhotoDeepView](installation.md#ollama).*

## 4. Relier PhotoDeepView à LM Studio

Dans PhotoDeepView, ouvrez **Fichier › Paramètres…** (sur Mac : menu **PhotoDeepView › Paramètres…**, ou Cmd + virgule).

**Onglet « Modèle d'IA »**
1. **Type de serveur** : choisissez **OpenAiCompatible** (c'est le type de LM Studio).
2. **Adresse du serveur** : `http://localhost:1234`.
3. Cliquez sur **Actualiser la liste**, puis choisissez **qwen/qwen3-vl-8b** dans **Modèle**.
4. Cliquez sur **Tester la connexion** : le message doit commencer par « Connecté ».
5. **Langue des descriptions** : la langue dans laquelle l'IA écrira (français par défaut si votre ordinateur est en français).

**Onglet « Recherche »**
1. Laissez coché **Utiliser le même serveur que le modèle d'IA**.
2. Choisissez le modèle **bge-m3** dans la liste.
3. Cliquez sur **Tester** : le message doit dire que le modèle fonctionne.

Cliquez sur **Enregistrer**.

![Paramètres](images/parametres.png)

## 5. Première utilisation

1. Dans la fenêtre principale, cliquez sur **Ajouter un dossier…** et choisissez un dossier de photos. Pour un premier essai, prenez un petit dossier (une centaine de photos).
2. Vérifiez que **Décrire avec l'IA** est coché, puis cliquez sur **Lancer l'indexation**.
3. Un bandeau bleu montre l'avancement. Les photos apparaissent dans la liste au fur et à mesure, avec leur description. Vous pouvez faire **Pause** ou **Arrêter** à tout moment : rien n'est perdu, et une nouvelle indexation reprend là où vous en étiez.
4. **Chercher.** Vérifiez que l'interrupteur **Langage naturel**, à côté du champ de recherche, est activé (c'est le réglage par défaut), puis tapez une phrase, par exemple « coucher de soleil sur la mer » ou « portrait en noir et blanc ». Les photos les plus ressemblantes viennent en premier.
5. **La fiche.** Cliquez sur une photo pour voir sa description, ses informations de prise de vue et les catalogues Lightroom qui la contiennent. Vous pouvez corriger la description : vos corrections ne seront jamais écrasées.
6. **En grand.** Double-cliquez sur une photo pour l'afficher en plein écran ; les flèches passent d'une photo à l'autre et **Espace** lance le diaporama. **Échap** ferme la visionneuse.
6. **Le chat.** Onglet **Chat** : posez une question sur la photo sélectionnée (« Donne-moi un titre poétique »). Si la réponse vous plaît, enregistrez-la dans la fiche.
7. **Clic droit sur une photo** : **Afficher dans le dossier**, **Ouvrir le fichier**, **Analyse par l'IA**, exporter, etc.

Pour aller plus loin (collections, doublons, personnes, export, Lightroom), lisez le **[guide utilisateur](guide-utilisateur.md)**.

## 6. Bon à savoir

- **Vos photos ne sont jamais modifiées, déplacées ni supprimées.** PhotoDeepView les lit et écrit uniquement dans sa propre base. Vos catalogues Lightroom ne sont jamais modifiés non plus.
- **Vos photos ne partent pas sur Internet.** L'IA tourne sur votre ordinateur, avec le modèle intégré ou LM Studio (ou sur un autre ordinateur de votre réseau si vous l'avez choisi). PhotoDeepView ne se connecte à Internet que si vous le demandez, par exemple pour télécharger un modèle.
- **Sauvegardes.** La base est dans le dossier des données (Mac : `~/Library/Application Support/PhotoDeepView/` ; Windows : `%LOCALAPPDATA%\PhotoDeepView\`). Incluez-le dans vos sauvegardes.
- **Mettre à jour.** Téléchargez la nouvelle version sur la même page et remplacez l'ancienne. Votre base et vos réglages sont gardés.

## 7. Si ça ne marche pas

| Problème | Solution |
|---|---|
| « Échec de la connexion » dans les paramètres | LM Studio est-il ouvert, et le serveur démarré (onglet Developer) ? L'adresse est-elle bien `http://localhost:1234` ? |
| La liste des modèles est vide | Téléchargez le modèle de vision dans LM Studio, puis cliquez sur **Actualiser la liste**. |
| Message « Pas assez de mémoire libre » (modèle intégré) | Fermez les autres logiciels, ou choisissez un modèle plus léger. |
| Les descriptions sont très lentes | Fermez les autres logiciels gourmands. Sur un PC sans carte graphique, essayez un modèle plus petit (Qwen3-VL 4B). |
| « Recherche en langage naturel indisponible » | Dans **Paramètres › Recherche**, choisissez bge-m3 en version GGUF et cliquez sur **Tester** : le message explique ce qui manque. |
| Le Mac refuse d'ouvrir PhotoDeepView | Voir l'étape 3 de « Sur Mac » ci-dessus (**Ouvrir quand même**). |
| Windows bloque le fichier | **Informations complémentaires**, puis **Exécuter quand même**. |

D'autres réponses dans la **[FAQ](faq.md)**.

---

PhotoDeepView est un logiciel libre ([licence MIT](../LICENSE.fr.md), sauf l'icône : photo © Micg, tous droits réservés), fourni « en l'état », sans aucune garantie : vous l'utilisez sous votre propre responsabilité. Si vous l'appréciez, vous pouvez [soutenir mon travail](soutenir.md).
