using System;
using Forms=System.Windows.Forms;

namespace VKiPT.Utilities
{
    public interface IProgressSink
    {
        void Phase(string text,int total);
        void Report(int current);
    }

    public class NullProgress:IProgressSink
    {
        public static readonly NullProgress Instance=new NullProgress();
        public void Phase(string text,int total){}
        public void Report(int current){}
    }

    // Compatibility adapter: callers keep the same owned modeless Show/Close
    // pattern and IProgressSink contract; no Revit API is moved off-thread.
    public class ProgressForm:IDisposable,IProgressSink
    {
        FluentProgressView view;
        bool disposed;
        public bool IsDisposed=>disposed||(view?.IsDisposed??false);
        public bool CancelRequested=>view?.CancelRequested??false;
        public void Show(Forms.IWin32Window owner=null)
        {
            if(IsDisposed)throw new ObjectDisposedException(nameof(ProgressForm));
            if(view!=null)throw new InvalidOperationException("Окно прогресса уже открыто.");
            view=new FluentProgressView(owner?.Handle??IntPtr.Zero,VersionInfo.Product+" "+VersionInfo.Short);
            view.Show();
        }
        void EnsureView()
        {
            if(IsDisposed)throw new OperationCanceledException();
            if(view==null)throw new InvalidOperationException("Сначала откройте окно прогресса.");
        }
        public void Phase(string text,int total){EnsureView();view.Phase(text,total);}
        public void Report(int current){EnsureView();view.Report(current);}
        public void Close(){Dispose();}
        public void Dispose()
        {
            if(disposed)return;disposed=true;view?.Dispose();
        }
    }
}
