# WFAS_Tools Update 2.0 first integration

Isolated dev/update-2.0 branch, source baseline Alpha 46f245073000dd57ac7d157f65872b0c3af27f0b (4.5.14), candidate 4.5.15 / Loader 4.5.15 / Bootstrap 2.0.0. Vendored exact common sources from Core edfa653a1e2eee9232b08209a52caf6188aa581b. No Alpha/Stable/main pointer or release changed; no engineering algorithm changes.

Bootstrap delegates to the selected real Loader in an immutable version directory, calls CoreLoader.Get before the existing ribbon initialization and acknowledges only successful startup. Existing Revit API binding and ribbon command routing must be checked in live Revit. Holds session pin until process exit even after failure. No second loader in the same process.

One-time approved closed-Revit migration supplies manifest, Bootstrap and local seed ZIP/descriptor, with legacy duplicate addin manifests removed. Alpha ONLY; exact installed Bootstrap and manifest. Fixed public GitHub repository, tag/source commit, digests and package checks on background download initiated by the existing update command. Local descriptor under store lease is repository provenance/integrity, not independent signature or adversarial same-user protection. No release published.

Legacy in-place refresh/install/rollback/queue and installer launch are guarded in versioned mode. Existing legacy installation path remains. This first candidate stages full updates only; hot activation, rollback UI, automatic check, shared Fluent UI, actual startup and Revit command binding, net48 metadata isolation and deployment acceptance remain to be done. No production deployment. CI workflow and real-package smoke follow.

CI builds actual 4.5.15 DLLs and a separate acceptance-only 4.5.16 pair with changed Loader, fixed Bootstrap, and no branch/version change. Rebuild verifies Bootstrap stability against product version changes. The C# smoke checks the real packages, PE identity, staging, next-start selection, acknowledgement, retention and rollback state. TEST_PAIR_ONLY must not be published. Migration layout is artifact-only, pending real Revit acceptance.
