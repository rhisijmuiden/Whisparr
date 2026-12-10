# Releasing the fork

The built-in updater reads the GitHub releases of `rhisijmuiden/Whisparr`
(configurable per install in the Info screen, or `GithubOwnerRepo` in `config.xml`).

| Channel    | Branch       | GitHub release        | Who gets it                         |
|------------|--------------|-----------------------|-------------------------------------|
| Production | `v2`         | full release          | every install                       |
| Test       | `v2-develop` | pre-release           | installs set to the Test channel    |

Test installs also take production releases when those are newer.

## Publish a release

```bash
distribution/release/publish-release.sh --version 2.3.0.4 --channel production
distribution/release/publish-release.sh --version 2.3.0.5 --channel test --runtimes "win-x64 linux-x64"
```

The script stamps the version and branch, publishes the backend for each runtime, builds the UI,
packages `Whisparr.<version>.<rid>.zip` (Windows) or `.tar.gz` (Linux, macOS), adds the NSIS
installer when `makensis` and `distribution/windows/setup/whisparr.nsi` exist, and creates the tag
and release with the `gh` CLI. Use `--build-only` to stop before publishing.

Asset names matter: the updater picks the asset by OS (`win`, `linux`, `linux-musl`, `osx`) and
architecture (`x64`, `arm64`, ...), and verifies the SHA-256 digest GitHub stores for each asset.

## How an install updates

* Info button (top right) > **Check for updates** queries GitHub right away.
* **Install update** downloads the package, verifies it, makes a backup and restarts through
  `Whisparr.Update`.
* With **Automatic** on, the scheduled check (every 6 hours) installs new versions by itself.
  It is off by default on every OS.
