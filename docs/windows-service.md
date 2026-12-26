# Running Whisparr as a Windows service

Whisparr has built-in Windows service support. The service is called `Whisparr`, starts with Windows
and keeps its data (database, config, logs) in `C:\ProgramData\Whisparr`.

## Option 1: installer

Run the Windows installer and choose to run Whisparr as a Windows service.

The installer limits the program and data folders to administrators and the account Whisparr runs as, because
anyone who can change those files (or read the API key in `config.xml`) can run code as that account. To change the
account or the start mode later, run the installer again so the permissions follow. Open Whisparr through the web
interface; to look in the data folder, use an administrator account. A data folder that already holds other files
keeps its own permissions; the installer notes that in `logs\setup.log`. Links (junctions) inside
Whisparr's own folders are removed, and the installer refuses a folder that is itself a link or, on a first install,
data that another Windows user made.

## Option 2: zip release with PowerShell (recommended for servers)

1. Download the `win-x64` zip and extract it, for example to `C:\Whisparr`.
2. Open PowerShell **as Administrator** and run:

   ```powershell
   cd C:\Whisparr\Whisparr
   powershell -ExecutionPolicy Bypass -File .\Install-WhisparrService.ps1 -InstallPath 'C:\Whisparr'
   ```

   To reach network shares or a NAS, run the service as a real account:

   ```powershell
   .\Install-WhisparrService.ps1 -InstallPath 'C:\Whisparr' -Credential (Get-Credential)
   ```

3. Browse to <http://localhost:6969>.

The script registers the service, sets it to *Automatic (Delayed Start)*, restarts it automatically after a crash,
optionally sets the service account and grants it access to `C:\ProgramData\Whisparr`.

The scripts live in [`distribution/windows/service`](../distribution/windows/service). They are also copied into the
Windows release zips.

To remove the service (your data is kept):

```powershell
.\Uninstall-WhisparrService.ps1
```

## Option 3: by hand

```powershell
# Install and start (runs as NT AUTHORITY\LocalService)
C:\Whisparr\Whisparr\Whisparr.Console.exe /i /exitimmediately

# Uninstall
C:\Whisparr\Whisparr\Whisparr.Console.exe /u /exitimmediately
```

## Updating

Built-in updates work while running as a service: Whisparr stops the service, replaces the files and starts it again.

## Notes

* `LocalService` cannot access mapped drives or UNC paths. Use `-Credential` or change the account in `services.msc`.
  Use UNC paths (`\\nas\media`) instead of mapped drive letters, which do not exist for services.
* Do not also start `Whisparr.exe` (tray) while the service runs: both use port 6969.
