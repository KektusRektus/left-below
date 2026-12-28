# Releases

Every finished step that players can see gets a release on GitHub with a Windows program (Patrik, 2026-12-25). GitHub builds it from a clean
checkout (`.github/workflows/release.yml`), so nothing that lies only on somebody's computer can get into it.

1. The whole suite has passed (`tools/tall.sh`) and `main` is pushed.
2. Write `docs/releases/v<version>.md`: what is new for a player, what is known to be wrong. It becomes the text of the release.
3. `git tag v<version>` and `git push origin v<version>`. A few minutes later the release is there, or the run has failed and nothing is published.

Versions: 0.x.0 for new things, 0.x.y for repairs.

The program is one file: Godot, .NET and the game's data are packed into it (`game/export_presets.cfg`). Before it is published the runner starts it in
an empty folder, once in the menu and once in a run, without a picture. How it looks and sounds has to be tried by somebody.
**Run workflow** on the Actions page builds without publishing; the program is then an artifact of the run.

The folder `assets/audio/music` is left out of every export, because what lies there (the placeholders of the first versions) has no licence. The game's
own music is in `assets/audio/ost`.
