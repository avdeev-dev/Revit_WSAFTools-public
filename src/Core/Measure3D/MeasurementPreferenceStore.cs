using System;
using System.IO;

namespace VKiPT.Utilities
{
    // Use the shared atomic same-directory settings store. A stale settings
    // window cannot overwrite another Revit process's newly saved choices.
    internal static class MeasurementPreferenceStore
    {
        internal static string FilePath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"WFAS_Tools","measurement3d-shortcuts.ini");
        internal static SettingsSnapshot Snapshot()=>new SettingsSnapshot(FilePath);
        internal static MeasurementPreferences Load(SettingsSnapshot snapshot)
        {
            if((snapshot.Original?.Length??0)>32768)throw new FormatException("Слишком большой файл настроек измерений.");
            var lines=snapshot.Lines();
            if(snapshot.Original!=null&&lines.Length==0)throw new FormatException("Файл настроек измерений пуст.");
            return MeasurementPreferences.Parse(lines);
        }
        internal static SettingsSnapshot Save(SettingsSnapshot snapshot,MeasurementPreferences value)
        {
            LocalSettingsFiles.Save(new[]{new SettingsWrite(snapshot,value.Serialize())});
            return new SettingsSnapshot(snapshot.Path);
        }
    }
}
