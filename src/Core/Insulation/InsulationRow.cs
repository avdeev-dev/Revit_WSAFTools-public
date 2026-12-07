using System.ComponentModel;

namespace VKiPT.Utilities
{
    // UI-only state; never store Revit objects or mutate the model from bindings.
    internal sealed class InsulationRow : INotifyPropertyChanged
    {
        internal bool Placeholder {get;set;}
        public bool Editable => !Placeholder;
        public string System {get;set;}
        public string Size {get;set;}
        public string SizeText => Size??"<нет>";
        private bool selected;
        private string type, thickness;
        public bool Checked {get=>selected;set{if(selected==value)return;selected=value;Changed(nameof(Checked));}}
        public string Type {get=>type;set{if(type==value)return;type=value;Changed(nameof(Type));}}
        public string Thickness {get=>thickness;set{if(thickness==value)return;thickness=value;Changed(nameof(Thickness));}}
        public event PropertyChangedEventHandler PropertyChanged;
        private void Changed(string name)=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(name));
    }
}
