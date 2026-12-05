# Update 2.1 candidate

Bootstrap 2.1.0 uses a separate %LOCALAPPDATA%/WFAS/Update21 product/year store. Install only with Revit closed; back up old installation and retain Update2 store. Do not mix Bootstrap hashes. Source is explicit per product/year; default GitHub catalog; Folder is trusted read-only share. Catalog publication, real SMB and Revit acceptance remain pending. No production release.

## Tools-specific changes
Remove duplicate height/plenum ribbon panel and reject retired engineering commands from old shortcuts. Keep legacy command classes/geometry to preserve contract and rollback; audit remaining QAT/settings references. Tasks: separate deferred WPF factory for each Revit host, show failure in pane, log creation exceptions, remove automatic legacy WinForms fallback. Default editor interaction for Tasks (not KeepAlive); verify real docking. Session core remains pinned. Not yet confirmed fixed in Revit.
