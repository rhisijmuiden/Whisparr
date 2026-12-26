# Releasing the fork

The built-in updater reads the GitHub releases of `rhisijmuiden/Whisparr`
(configurable per install in the Info screen, or `GithubOwnerRepo` in `config.xml`).

| Channel    | Branch       | GitHub release        | Who gets it                         |
|------------|--------------|-----------------------|-------------------------------------|
| Production | `v2`         | full release          | every install                       |
| Test       | `v2-develop` | pre-release           | installs set to the Test channel    |

Test installs also take production releases when those are newer.

## Publish a release

Actions tab > **Release** > **Run workflow**, pick the channel and leave the version empty for the
next free number. The workflow (`.github/workflows/release.yml`):

1. builds the Windows installer and `Whisparr.<version>.win-x64.zip` on Windows;
2. installs an older build, lets it update itself to the new one, reinstalls and uninstalls
   (`distribution/windows/setup/Test-Installer.ps1`);
3. builds the Linux and macOS packages;
4. publishes everything as release `v<version>`, only when all of the above succeeded.

Pull requests that change the packaging run steps 1 and 2 and never publish.

### Without GitHub Actions

```bash
distribution/release/publish-release.sh --version 2.3.0.13 --channel production
distribution/release/publish-release.sh --version 2.3.0.14 --channel test --runtimes "win-x64 linux-x64"
```

This stamps the version and branch, builds and packages every runtime and creates the release with
the `gh` CLI. Use `--build-only` to stop before publishing. The Windows installer has to be built on
Windows with `distribution/windows/setup/build-installer.ps1` and attached by hand.

Asset names matter: the updater picks the asset by OS (`win`, `linux`, `linux-musl`, `osx`) and
architecture (`x64`, `arm64`, ...), and verifies the SHA-256 digest GitHub stores for each asset.

## How an install updates

* Info button (top right) > **Check for updates** queries GitHub right away.
* **Install update** downloads the package, verifies it, makes a backup and restarts through
  `Whisparr.Update`.
* With **Automatic** on, the scheduled check (every 6 hours) installs new versions by itself.
  It is off by default on every OS.
