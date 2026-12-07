"""Static acceptance checks for multi-ribbon state persistence and startup restoration."""
from pathlib import Path

root = Path(__file__).resolve().parents[2]

def read(path):
    return (root / path).read_text(encoding="utf-8-sig")

session = read("src/Core/CommandStrip/CommandStripSession.cs")
loader = read("src/Loader/App.cs")
host = read("src/Core/Tasks/TasksHost.cs")
state = read("src/Shared/CommandStripState.cs")
tests = read("tools/network-tests/CommandStripStateTests.cs")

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

if "public static void RestoreCommandStrip(UIApplication app)" not in host or "CommandStripSession.Restore(app)" not in host:
    raise SystemExit("TasksHost does not expose the restore bridge")
print("PASS: Core exposes a startup restoration bridge")

start = loader.find("static void StartTasksOnce")
end = loader.find("#if !REVIT2024", start)
if start < 0 or end < 0:
    raise SystemExit("Loader first-idle startup hook not found")
startup = loader[start:end]
if "if (uiapp.ActiveUIDocument == null) return;" not in startup:
    raise SystemExit("Startup does not wait for an active model")
if "RestoreCommandStrip" not in startup or "_tasksApp.Idling -= StartTasksOnce" not in startup:
    raise SystemExit("Startup does not restore and then release its Idling hook")
if startup.find("RestoreCommandStrip") > startup.find("_tasksApp.Idling -= StartTasksOnce"):
    raise SystemExit("Idling hook is removed before restoration")
print("PASS: startup waits for first active model, restores saved strips, then unsubscribes")

if "internal static CommandStripState Parse(string value)" not in state or "v1|" not in state:
    raise SystemExit("Versioned command-strip state codec missing")
if "CommandStripStateTests.Run(Check);" not in read("tools/network-tests/Program.cs") or "unknown state version fails closed" not in tests:
    raise SystemExit("Command-strip persistence regression tests are not wired")
print("PASS: versioned state codec and regression tests are wired")
