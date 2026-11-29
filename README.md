# Quest Tracker for SPT 5

This fork targets the Windows SPT 5.0.0 mod-enabled build for EFT 1.3.5.1.48982. It uses SPT's IL2CPP plugins and the UI bundle from the author's [Quest Tracker 1.7.0 release](https://github.com/DrakiaXYZ/SPT-QuestTracker/releases/tag/1.7.0).

Build with the .NET 10 SDK and the references from your own SPT installation. From the repository root, run the following with your installation path.

```powershell
dotnet build DrakiaXYZ-QuestTracker.csproj -c Package -p:GameDir=D:/Games/SPT
```

Place `bin/Package/net10.0/DrakiaXYZ-QuestTracker.dll` and `questtrackerui.bundle` together in `BepInEx/plugins/DrakiaXYZ-QuestTracker`. To create an installable ZIP archive, run `.\package.ps1 -bundlePath <path-to-questtrackerui.bundle>`.
