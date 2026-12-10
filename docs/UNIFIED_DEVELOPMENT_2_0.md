# Unified development 2.0 — product source baseline

Integration candidate only. Historical source baseline: 008ccd0f60bf87462ac16208b1da05877d03448d (4.7.8); current candidate version is 4.7.10. Current branch: dev/unified-development-2.0, Core source pin for Update 2.1 and Update 3.0 snapshots is public WFAS_Core commit d3bb31870f36d90076599ba5640df67ca7033c76. The multiribbon, visibility/worksets, AutoGap, pipe spacing and elevation inheritance implementation remain product-owned. WIP engineering behavior requires live Revit acceptance. Owner decision 2026-12-07/08 supersedes all previous Alpha/Stable references: one main branch, no update channels, one release stream. ToolsRegistry statuses are Stable, Experimental, Service and Retired; Stable is only a tool status.


## Update3 Bootstrap pilot source integration

Added a separate `VKiPT.Utilities.Bootstrap.Update3` project, not the legacy BootstrapApp. Its Revit `IExternalApplication` entry seeds the channel-free Update3 store from a verified initial descriptor/archive, checks exact Loader/Core assembly identities, activates only the selected version, acknowledges only after Loader startup returns success, and holds the store pin until Loader shutdown completes. Partial startup failures do not trigger same-process fallback or release the pin. The Core WFAS.Update3 source snapshot is pinned by `WFAS_CORE_SOURCE.txt` to public Core commit d3bb31870f36d90076599ba5640df67ca7033c76; this isolates the legacy Update2 Bootstrap types. A separate pilot .addin manifest and CI build step compile the Bootstrap for Revit 2024–2027. This pilot does not replace the root employee manifest, package a seed, provide the new update UI, or authorize employee use. The old Update2 build job remains temporarily for comparison and is not the new distribution path.


## Update3 first-install package pilot

Added a channel-free canonical seed producer, regression tests, a C# verification runner compiled from the exact vendored Update3 Bootstrap sources, a text-based CMD instruction guide for employee-side manual commands, and a per-Revit-year first-install packaging pipeline. The installer refuses existing user/global WFAS manifests, existing Update2/Update3 stores and Command Strip prototypes; it never overwrites or removes an existing install. It stages the Bootstrap manifest and seed under the current user's Addins profile. On first Revit startup, the pilot Bootstrap verifies the exact seed and initializes the local Update3 version store. CI builds the product Loader/Core and Bootstrap for Revit 2024–2027, verifies the seed with the C# PackageVerifier, checks the outer installer ZIP and checksum inventory, and uploads separate pilot artifacts. This is still not an employee release: no active root .addin switch, no real Revit startup test, no live SMB publication and no employee rollout. SHA256 is integrity checking, not independent publisher authentication.

The unified candidate workflow is a temporary development check, not a release channel. The employee-facing first-install guide is CMD text entered line by line; it is not a BAT file or executable script. Legacy Alpha/Update2 workflows and scripts are superseded and must not be used for new distribution.

Update3 first-install pipeline hardening: the BAT now tracks ownership of its staging directory and only removes a stage it successfully created (a random-name collision is never deleted). The outer verifier accepts only empty ZIP directory entries, normalizes PowerShell's uppercase SHA256 output, and still requires a complete file checksum inventory. The unified-candidate workflow no longer invokes the legacy Alpha/Update2 panehost build or uploads its WIP artifact; the Update3 channel-free first-install package is the sole product package build in this workflow.


## Decision update — 2026-12-10

The owner has cancelled Alpha/Stable branches and update channels. Use one main branch and one release stream. Older references in this file to Alpha/Stable packaging are historical and superseded. The candidate contains a CMD text installation guide and a first-install package producer; this does not prove live Revit startup or employee acceptance. Do not merge to main or publish before practical acceptance.

## ToolsRegistry pilot — 2026-12-10

WFAS_Core public candidate source contract ToolRegistry.cs is pinned at Core commit d3bb31870f36d90076599ba5640df67ca7033c76. WFAS_Tools vendors that exact source into its independent Loader assembly and builds a product-owned catalog from FeatureKeys and registered ribbon commands.

- Stable and Service tools are available by default.
- Experimental tools are available only in the existing explicit Test mode.
- Retired and unknown IDs are unavailable.
- The registry does not replace permissions. Its shared API uses ToolKind and ToolMode.
- The initial product mapping preserves the former TestFeatures set as Experimental, moves already migrated height/ceiling commands to Retired, and classifies existing service actions as Service.

This is an implementation candidate only. Revit 2024–2027 CI must pass after this commit, then runtime ribbon/QAT behavior must be accepted in Revit. Calculations and PBCord adapters are not yet integrated.


## Simple hot update — 2026-12-10

The Update3 versioned path no longer calls MetadataWorker, Metadata48 or PEReader compatibility gates. Bootstrap verifies package SHA256 and built-in AssemblyName/Version identity; the Loader validates required command types after loading. The old Update2 metadata/signature path is legacy and is not used by the clean Update3 first-install route.
