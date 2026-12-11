# Server build kit (plex-server)

Scripts for the build kit in `C:\ProgramData\WhisparrBuild` on the Windows server. They build a
`win-x64` package from a commit of this repository and deploy it over the running service.

| Script | What it does |
| --- | --- |
| `build.ps1` | Downloads commit `$sha`, sets `AssemblyVersion` to `$ver`, builds .NET + UI into `package\`. Log: `build.log`. |
| `frontend.ps1` | UI part of the build (yarn install + webpack). Started by `build.ps1` in parallel with the .NET build. Log: `frontend.log`. |

`$sha` and `$ver` are set at the top of `build.ps1` on the server; this copy keeps the placeholders
`__SHA__` / `__VER__`. `deploy.ps1`, `builddeploy.ps1` and `uibuild.ps1` live only on the server.

## Speed-ups

- `node_modules` is kept between builds (moved aside while the source is replaced), so `yarn install`
  only checks the lockfile instead of installing ~700 packages.
- The built UI is cached in `uicache\` together with a SHA-256 over every frontend input
  (`frontend\**`, `package.json`, `yarn.lock`, `tsconfig.json`, `.yarnrc`). When the hash matches, the
  UI build is skipped and the cached UI is used. `$env:WHISPARR_FORCE_UI = '1'` forces a rebuild.
- When the UI has to be built it runs at the same time as the .NET build.
- yarn is installed once into the kit's node folder instead of `npx yarn@...` on every run, and webpack
  is called directly (skipping the `prebuild` rimraf glob over `node_modules`).
- Folders are deleted with `rd /s /q`, copied with `robocopy /MT` and the source zip is unpacked with `tar`
  (PowerShell Remove-Item/Copy-Item/Expand-Archive took over a minute on the source step).
- `-nodeReuse:false` so no idle MSBuild nodes keep files locked after a build, and `-tl:off` so the
  live progress display does not flood `build.log`.

Every `STEP` line in `build.log` shows the time and seconds since start.
