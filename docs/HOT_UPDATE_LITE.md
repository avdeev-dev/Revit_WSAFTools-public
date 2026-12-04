# Hot Update Lite integration experiment

Pinned WFAS Core source: 89a90bb8ec7d3dfadf7d7cc9770b5db43f44341c. The 2024 loader uses the experimental in-process reflection-only metadata gate, retaining the existing asynchronous single-writer interface. This branch is for loader compilation and Windows host tests only. Existing package/installation policies and versions remain unchanged deliberately: no release, deployment or approved Worker-free package. Bump Loader and product versions before packaging. No Revit runtime acceptance. See Core docs/HOT_UPDATE_LITE.md.

Reader source updated to Core 17d209bb98a77483171e953cceebc562701fbb2e after successful standalone CI 47248885976; actual loader-host acceptance pending.
