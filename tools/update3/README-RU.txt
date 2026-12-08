WFAS_Tools 4.7.9 — Update 3 first-install pilot
Revit 2024–2027 | engineering validation package, NOT an employee release

PURPOSE
This package validates the new channel-free Update 3 first-install path. It is not approved for general employee rollout and must be tested only on a clean Windows profile / test workstation.

INSTALL
1. Close every Revit process.
2. Extract the complete ZIP to a normal local folder. Do not run INSTALL.bat from inside an archive viewer.
3. Run INSTALL.bat by double-clicking. No administrator rights, PowerShell, Git, .NET SDK or separately distributed EXE are required.
4. The BAT verifies the listed SHA256 values and refuses to overwrite an existing WFAS install, legacy Update2 store, global install or Command Strip prototype.
5. Start the matching Revit year. Bootstrap verifies the seed descriptor/archive and its own exact DLL hash, then places the verified Loader/Core version in %LOCALAPPDATA%\WFAS\Update3\WFAS_Tools\YEAR.
6. Confirm that WFAS_Tools starts and the ribbon loads. The Update 3 update window is not connected yet; the update button displays a pilot notice.

INSTALLED FILES
- %APPDATA%\Autodesk\Revit\Addins\YEAR\VKiPT_Utilities.addin
- %APPDATA%\Autodesk\Revit\Addins\YEAR\VKiPT_Utilities\VKiPT.Utilities.Bootstrap.Update3.dll
- Temporary seed.zip and seed-release.txt are removed by Bootstrap only after successful activation and exact descriptor match.
- Loader/Core versions are stored under %LOCALAPPDATA%\WFAS\Update3\WFAS_Tools\YEAR.

LIMITATIONS
- This is a first-install pilot, not an update/repair tool for an existing installation.
- It does not publish to GitHub or a network share.
- It does not replace the current employee .addin manifest or any existing release.
- The package SHA256 list provides integrity checking, not independent publisher authentication.
- CI builds all four target frameworks and verifies the package with the same C# verifier source as Bootstrap. CI does not start Revit.
- Live Revit startup, ribbon behavior, shutdown, restart, rollback and clean-profile acceptance are still required.
