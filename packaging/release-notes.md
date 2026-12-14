## Télécharger / Download

| Système | Fichier |
|---|---|
| **Windows 11** (64 bits) | `PhotoDeepView-…-Windows-x64.exe` : double-cliquez, rien à installer. |
| **macOS 14 (Sonoma) ou plus récent, Mac Apple Silicon** (M1 à M5) | `PhotoDeepView-…-macOS-AppleSilicon.zip` : décompressez, glissez **PhotoDeepView** dans **Applications**. |

**Premier lancement.** Ces versions ne sont pas encore signées par un certificat payant :
- **Windows** affiche « Windows a protégé votre ordinateur » : cliquez **Informations complémentaires**, puis **Exécuter quand même**.
- **Mac** refuse d'abord l'ouverture : ouvrez **Réglages Système › Confidentialité et sécurité**, puis cliquez **Ouvrir quand même** en bas de la page. Pas à pas et solution de secours : [Mise en route, Sur Mac](https://github.com/grmic/PhotoDeepView/blob/__TAG__/docs/mise-en-route.md#sur-mac-autoriser-lapplication-au-premier-lancement). Mac à puce Apple uniquement.

**Vérifier le téléchargement (facultatif).** `SHA256SUMS.txt` donne l'empreinte de chaque fichier : comparez-la avec `shasum -a 256 <fichier>` (Mac) ou `Get-FileHash <fichier>` (Windows, PowerShell). Les deux doivent être identiques.

Pour l'IA, il faut aussi LM Studio ou Ollama : voir le guide **[Mise en route](https://github.com/grmic/PhotoDeepView/blob/__TAG__/docs/mise-en-route.md)**.

**First launch.** These builds are not signed with a paid certificate yet. On **Windows**, click **More info** then **Run anyway**. On **Mac**, open **System Settings › Privacy & Security** and click **Open Anyway** (step by step and fallback: [Getting started, On Mac](https://github.com/grmic/PhotoDeepView/blob/__TAG__/docs/en/getting-started.md#on-mac-allowing-the-app-at-first-start); Apple silicon only). To check a download, compare its SHA-256 with `SHA256SUMS.txt` (`shasum -a 256 <file>` on Mac, `Get-FileHash <file>` in PowerShell). For the AI part you also need LM Studio or Ollama: see the **[Getting started](https://github.com/grmic/PhotoDeepView/blob/__TAG__/docs/en/getting-started.md)** guide.

Les modifications de cette version sont dans le [CHANGELOG](https://github.com/grmic/PhotoDeepView/blob/__TAG__/CHANGELOG.md).

---

Licence MIT, sans garantie ; l'icône (photo © Micg) est hors licence, tous droits réservés. / MIT licence, no warranty; the icon (photo © Micg) is excluded, all rights reserved.
