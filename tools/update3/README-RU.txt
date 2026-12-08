WFAS_Tools 4.7.9 — Update 3 first-install integration pilot
Revit 2024–2027 | engineering validation package, NOT an employee release

PURPOSE
This package validates the channel-free Update 3 first-install and update path. It is not approved for general employee rollout and must be tested only on a clean Windows profile / test workstation.

INSTALL
1. Close every Revit process.
2. Extract the complete ZIP to a normal local folder. Do not run INSTALL.bat from inside an archive viewer.
3. Run INSTALL.bat by double-clicking. No administrator rights, PowerShell, Git, .NET SDK or separately distributed EXE are required.
4. The BAT verifies the listed SHA256 values and refuses to overwrite an existing WFAS install, legacy Update2 store, global install or Command Strip prototype.
5. Start the matching Revit year. Bootstrap verifies the seed descriptor/archive and its own exact DLL hash, then places the verified Loader/Core version in %LOCALAPPDATA%\WFAS\Update3\WFAS_Tools\YEAR.
6. Open «Обновить» to use the Update 3 window. It supports a single latest GitHub release or an administrator-published network folder, verifies the descriptor/archive, stages a compatible update, and offers rollback to the previous accepted version.
7. Hot activation is attempted only through the existing Loader metadata gate at a safe Revit idle point after the update window is closed. Incompatible Loader/dependency changes are deferred to the next Revit start.

INSTALLED FILES
- %APPDATA%\Autodesk\Revit\Addins\YEAR\VKiPT_Utilities.addin
- %APPDATA%\Autodesk\Revit\Addins\YEAR\VKiPT_Utilities\VKiPT.Utilities.Bootstrap.Update3.dll
- Temporary seed.zip and seed-release.txt are removed by Bootstrap only after successful activation and exact descriptor match.
- Loader/Core versions and Update 3 settings are stored under %LOCALAPPDATA%\WFAS\Update3\WFAS_Tools\YEAR.

LIMITATIONS
- This is a first-install integration pilot, not an update/repair tool for an existing installation.
- It does not publish to GitHub or a network share; administrators publish separately.
- The package SHA256 list provides integrity checking, not independent publisher authentication.
- CI builds all four target frameworks and verifies the package with the same C# verifier source as Bootstrap. CI does not start Revit.
- Live Revit startup, ribbon behavior, update/download, hot activation, next-start update, rollback, shutdown and clean-profile acceptance are still required.
- The primary employee .addin manifest remains unchanged. Do not distribute this pilot to employees.
