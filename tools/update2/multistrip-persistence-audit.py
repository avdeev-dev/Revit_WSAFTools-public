"""Static acceptance checks for multi-ribbon persistence and the single Idling pump."""
from pathlib import Path

root = Path(__file__).resolve().parents[2]

def read(path):
    return (root / path).read_text(encoding="utf-8-sig")

session = read("src/Core/CommandStrip/CommandStripSession.cs")
loader = read("src/Loader/App.cs")
host = read("src/Core/Tasks/TasksHost.cs")
state = read("src/Shared/CommandStripState.cs")
tests = read("tools/network-tests/CommandStripStateTests.cs")
program = read("tools/network-tests/Program.cs")

required = (
    "command-strip-state.txt",
    "LoadSections()",
    "SaveSections(showTasks,showVisibility)",
    "internal static void Restore(UIApplication app)",
    "OpenSession(app,saved.Tasks,saved.Visibility,false)",
)
for item in required:
    if item not in session:
        raise SystemExit("Multi-ribbon persistence contract missing: " + item)
    print("PASS: multi-ribbon state contract:", item)

normalized_session = "".join(session.split())
if "internalstaticvoidOnIdling(UIApplicationapp)" not in normalized_session or "current.Tick(app);" not in session:
    raise SystemExit("Core does not expose the shared Idling pump")
if "ui.Idling+=Idle" in normalized_session or "ui.Idling-=Idle" in normalized_session or "IdlingEventArgs" in session:
    raise SystemExit("CommandStripSession must not subscribe to the Idling event it is running inside")
print("PASS: Core session is ticked by the existing Loader callback; no nested Idling subscription")

if "public static void RestoreCommandStrip(UIApplication app)" not in host or "CommandStripSession.OnIdling(app)" not in host:
    raise SystemExit("TasksHost does not expose the shared Idling pump")
print("PASS: Core exposes the shared restoration and session-pump bridge")

start = loader.find("static void StartTasksAndCommandStripPump")
end = loader.find("#if !REVIT2024", start)
if start < 0 or end < 0:
    raise SystemExit("Loader command-strip Idling pump not found")
pump = loader[start:end]
if "RestoreCommandStrip" not in pump:
    raise SystemExit("Loader does not invoke the Core pump")
if "app.Idling -= StartTasksAndCommandStripPump;" in pump:
    raise SystemExit("Loader removes the shared Idling pump before Revit shutdown")
if "app.Idling += StartTasksAndCommandStripPump;" not in loader:
    raise SystemExit("Loader does not register the shared Idling pump")
shutdown = loader[loader.find("public Result OnShutdown"):]
if "app.Idling -= StartTasksAndCommandStripPump;" not in shutdown:
    raise SystemExit("Loader does not release the shared Idling pump on shutdown")
print("PASS: Loader retains one Idling hook for strip restoration/ticking and releases it on shutdown")

if "internal static CommandStripState Parse(string value)" not in state or "v1|" not in state:
    raise SystemExit("Versioned command-strip state codec missing")
if "CommandStripStateTests.Run(Check);" not in program or "unknown state version fails closed" not in tests:
    raise SystemExit("Command-strip persistence regression tests are not wired")
print("PASS: versioned state codec and regression tests are wired")
