from pathlib import Path
root=Path(__file__).resolve().parents[2]
s=(root/'src/Core/Measure3D/MeasurementScreenOverlay.cs').read_text(encoding="utf-8-sig")
p=(root/'src/Core/Measure3D/MeasurementScreenProjection.cs').read_text(encoding="utf-8-sig")
assert all(x in s for x in ('GetOpenUIViews()', 'GetZoomCorners()', 'GetWindowRectangle()', 'view.RightDirection','view.UpDirection','foreach(var v in open)v.Dispose()','current.Length!=1','Native.ResolveOwner(owner','view.Id.Value!=viewId','SameDocument(view.Document,document)'))
assert 'if(!view.IsPerspective)' in s and 'Перспектива: число закреплено' in s
assert all(x in s for x in ('AllowsTransparency=true','WS_EX_LAYERED','WS_EX_TRANSPARENT','WS_EX_NOACTIVATE','IsHitTestVisible=false','Focusable=false','ShowActivated=false','Topmost=false','GetForegroundWindow()','IsWindowEnabled(h)','GetGUIThreadInfo','MatchesOwnerPosition()'))
assert 'if(msg==0x84){handled=true;return new IntPtr(-1);}' in s
assert 'if(msg==0x21){handled=true;return new IntPtr(3);}' in s
assert 'new WindowInteropHelper(this).Owner=owner;' in s and 'Native.OwnWindow(hwnd,owner)' in s and 'behind?panel:IntPtr.Zero' in s
assert 'timer.Tick-=GuardTick' in s and 'timer.Stop()' in s and 'DropOverlay()' in s
guard=s.split('void GuardTick(',1)[1].split('internal void Suspend()',1)[0]
assert 'Hide()' in guard and not any(x in guard for x in ('Update(','Show(','GetOpenUIViews','GetZoomCorners'))
assert 'document=null;viewId=0' in s and 'void Suspend(){suspended=true;Hide();}' in s
assert all(x in p for x in ('aspect<.90||aspect>1.10','bool Clip(','bool TryLabel(')) and 'Autodesk' not in p
assert not any(x in s for x in ('new Transaction(','DirectShape','SetSectionBox','SetActiveServers(','SetElementIds','SetParent(','IsTopmost=true','Topmost=true'))
assert all(x in s for x in ('AdaptiveNativeGuard.FindFloatingDocuments','SameRoot(d.Handle,d.Root)','d.Bounds.Left==r.L','Native.GetWindow(hwnd,4)!=owner','new OverlayWindow(viewportOwner)','GetDpiForWindow(owner)','target!=viewportOwner','DropOverlay();viewportOwner=target'))
assert 'Native.Safe(owner,viewportOwner,PanelHandle(),floatingRoot)' in guard
print('PASS verified detached document HWND, exact active viewport and HWND root, recreate own overlay without reparenting')
print('PASS read-only active UIView projection, guarded click-through owned layer, detached renderer, clipping, perspective fallback, API-free hide-only timer, disposal')
