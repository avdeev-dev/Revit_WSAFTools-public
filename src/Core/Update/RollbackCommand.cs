using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using Autodesk.Revit.Attributes;
using IExternalCommand = Autodesk.Revit.UI.IExternalCommand;
using ExternalCommandData = Autodesk.Revit.UI.ExternalCommandData;
using Result = Autodesk.Revit.UI.Result;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.ReadOnly)]
    public class RollbackCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, Autodesk.Revit.DB.ElementSet elements)
        {
            try
            {
                // Modal on Revit's UI thread. No Application instance, global resources or nested dispatcher.
                var window = new VersionHistoryWindow(PackageSafety.RevitYear);
                var owner = data.Application.MainWindowHandle;
                if (owner == IntPtr.Zero) throw new InvalidOperationException("Не найдено главное окно Revit.");
                new WindowInteropHelper(window).Owner = owner;
                window.ShowDialog();
                return Result.Succeeded;
            }
            catch (Exception ex) { CrashLog.Write(ex, "управление версиями"); message = ex.Message; return Result.Failed; }
        }
    }

    // The row holds the exact snapshot path (not its visible row index after sorting).
    public sealed class VersionHistoryRow
    {
        internal string Path;
        internal bool Valid;
        public string Version { get; set; }
        public DateTime Date { get; set; }
        public string Integrity { get; set; }
        public string Recovery { get; set; }
    }

    internal sealed class VersionHistoryWindow : Window
    {
        readonly string _year;
        readonly PanePalette _p;
        readonly DataGrid _grid;
        readonly Button _restore, _open, _close;
        bool _busy;

        public VersionHistoryWindow(string year)
        {
            _year = year;
            _p = PanePalette.Make(FluentTheme.RevitDark());
            Title = "ВКиПТ Утилиты — Управление версиями";
            Width = 820; Height = 540; MinWidth = 440; MinHeight = 340;
            ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.CanResize;
            FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
            Background = _p.Bg; Foreground = _p.Text;
            // WPF native chrome manages dragging, resizing and DPI. Resources are window-local.
            Resources[SystemColors.HighlightBrushKey] = _p.Sel;
            Resources[SystemColors.HighlightTextBrushKey] = _p.SelText;
            Resources[SystemColors.InactiveSelectionHighlightBrushKey] = _p.Sel;
            Resources[SystemColors.InactiveSelectionHighlightTextBrushKey] = _p.SelText;

            var root = new Grid { Margin = new Thickness(20) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Content = root;
            var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            heading.Children.Add(new TextBlock { Text = "Управление версиями", TextWrapping = TextWrapping.Wrap, FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = _p.Text });
            heading.Children.Add(new TextBlock { Text = "Revit " + year + "  ·  Активное ядро: " + UpdateService.Show(UpdateService.Current), Foreground = _p.Text2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) });
            root.Children.Add(heading);

            _grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false,
                SelectionMode = DataGridSelectionMode.Single, SelectionUnit = DataGridSelectionUnit.FullRow,
                HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                HorizontalGridLinesBrush = _p.Border, Background = _p.Card, Foreground = _p.Text,
                BorderThickness = new Thickness(0), RowBackground = _p.Card, AlternatingRowBackground = _p.Ctl,
                MinRowHeight = 34, ColumnHeaderHeight = 34 };
            var header = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
            header.Setters.Add(new Setter(Control.BackgroundProperty, _p.Ctl));
            header.Setters.Add(new Setter(Control.ForegroundProperty, _p.Text2));
            header.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 4, 8, 4)));
            _grid.ColumnHeaderStyle = header;
            ScrollViewer.SetHorizontalScrollBarVisibility(_grid, ScrollBarVisibility.Auto);
            ScrollViewer.SetVerticalScrollBarVisibility(_grid, ScrollBarVisibility.Auto);
            AddColumn("Версия", "Version", 105);
            AddColumn("Дата", "Date", 145, "dd.MM.yyyy HH:mm");
            AddColumn("Целостность", "Integrity", 170);
            AddColumn("Восстановление", "Recovery", 180);
            var rows = VersionSnapshots.List(year).Select(path =>
            {
                bool valid = VersionSnapshots.Valid(path, year);
                return new VersionHistoryRow { Path = path, Valid = valid, Version = VersionSnapshots.Version(path),
                    Date = Directory.GetCreationTime(path), Integrity = valid ? "SHA-256 OK" : "Не проверена / ошибка",
                    Recovery = valid ? "Проверка при откате" : "Недоступно" };
            }).ToArray();
            _grid.ItemsSource = rows;
            var card = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = _p.Border,
                Background = _p.Card, Padding = new Thickness(4), Child = _grid };
            Grid.SetRow(card, 1); root.Children.Add(card);
            var hint = new TextBlock { Text = rows.Length == 0 ? "Резервных копий пока нет." :
                "Совместимые копии можно восстановить без перезапуска. Для полного отката закройте Revit и используйте GUI Installer. Непроверенные копии не восстанавливаются автоматически.",
                TextWrapping = TextWrapping.Wrap, Foreground = _p.Text2, Margin = new Thickness(0, 12, 0, 10) };
            Grid.SetRow(hint, 2); root.Children.Add(hint);
            var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            _open = MakeButton("Папка копий…", false);
            _restore = MakeButton("Восстановить выбранную", true);
            _close = MakeButton("Закрыть", false);
            _close.IsCancel = true;
            actions.Children.Add(_open); actions.Children.Add(_restore); actions.Children.Add(_close);
            Grid.SetRow(actions, 3); root.Children.Add(actions);
            _grid.SelectionChanged += (s, e) => RefreshActions();
            _restore.Click += (s, e) => RestoreSelected();
            _open.Click += (s, e) => OpenFolder();
            Closing += (s, e) => { if (_busy) e.Cancel = true; };
            if (rows.Length > 0) _grid.SelectedIndex = 0;
            RefreshActions();
        }

        void AddColumn(string title, string property, double width, string format = null)
        {
            var binding = new Binding(property);
            if (format != null) binding.StringFormat = format;
            _grid.Columns.Add(new DataGridTextColumn { Header = title, Binding = binding, Width = new DataGridLength(width) });
        }

        Button MakeButton(string text, bool primary)
        {
            // Native WPF Button keeps keyboard focus, automation and the standard click lifecycle.
            return new Button { Content = text, Background = primary ? _p.Accent : _p.Ctl,
                Foreground = primary ? _p.AccentText : _p.Text, BorderBrush = _p.Border,
                BorderThickness = new Thickness(1), Padding = new Thickness(14, 7, 14, 7),
                Margin = new Thickness(4, 2, 0, 2), MinHeight = 34 };
        }

        void RefreshActions()
        {
            _restore.IsEnabled = !_busy && _grid.SelectedItem is VersionHistoryRow row && row.Valid;
            _open.IsEnabled = _close.IsEnabled = _grid.IsEnabled = !_busy;
        }

        void OpenFolder()
        {
            if (_busy) return;
            try
            {
                string path = VersionSnapshots.Back(_year);
                Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error); }
        }

        void RestoreSelected()
        {
            if (_busy || !(_grid.SelectedItem is VersionHistoryRow row) || !row.Valid) return;
            _busy = true; RefreshActions();
            bool closeAfter = false;
            try
            {
                VersionSnapshots.Verify(row.Path, _year);
                if (MessageBox.Show(this, "Восстановить версию " + row.Version + "? Текущая версия будет сохранена.", Title,
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                var loader = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "VKiPT.Utilities" && !a.IsDynamic);
                var method = loader?.GetType("VKiPT.Utilities.Loader.CoreLoader")?.GetMethod("RollbackCompatible", BindingFlags.Public | BindingFlags.Static);
                string result = method?.Invoke(null, new object[] { row.Path, _year }) as string;
                if (result == null)
                {
                    MessageBox.Show(this, "Копия требует полной установки. Закройте Revit и выберите её в GUI Installer 1.2.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                MessageBox.Show(this, result, Title, MessageBoxButton.OK, MessageBoxImage.Information);
                closeAfter = true;
            }
            catch (Exception ex)
            {
                var error = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                VersionSnapshots.Log(_year, "Ошибка отката: " + error.Message);
                MessageBox.Show(this, error.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally { _busy = false; RefreshActions(); }
            if (closeAfter) Close();
        }
    }
}
