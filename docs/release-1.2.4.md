## Pickroute 1.2.4

Fixes after 1.2.3. Blocking a region now also keeps CS2 from putting you there through a relay you left on, and the app sees a new version sooner. Nothing to do when you update: your settings, servers, regions, accounts and presets carry over.

### What changed
- **Blocked regions stay blocked.** CS2 measures every region through the relays you left on, so with Stockholm blocked it could still put you in Stockholm through Frankfurt. The only thing that stops that is CS2's own Max Acceptable Matchmaking Ping. The Regions page now works out the value that keeps your blocked regions out and sets it for you with one button, on every account on this PC, with a backup first and Undo. If CS2 is open it waits until CS2 closes. When no safe value fits, the page says which region to turn off instead.
- **Matches in a blocked region are seen.** A match in a Valve site with no relays of its own (Datapacket Stockholm) now counts as its city, so the warning that a match landed in a blocked region shows.
- **Close and reopen CS2.** The notice now also shows when you only use Regions, since without CS2's console log the app can't see where your matches are.
- **Bug reports.** The report .zip keeps CS2's ping table to Valve's regions, so a match in a blocked region shows how CS2 got there.
- **Updates are seen sooner.** When the app opens and the last update check is 12 hours old or more, it checks again. Nothing installs until you click Update. Settings > Privacy > What the app contacts says when this second check asks GitHub.
- The full list is in the [CHANGELOG](https://github.com/Sepd0x/pickroute/blob/main/CHANGELOG.md).

### The download
- This release has only `Pickroute.exe`, with its `.sha256` and signature. 1.0.0 and newer update themselves as before.
- To check the download, compare its SHA-256 with the one on the website or in the README (Check your download), or run `gh attestation verify Pickroute.exe -R Sepd0x/pickroute --signer-workflow Sepd0x/pickroute/.github/workflows/release.yml`.
