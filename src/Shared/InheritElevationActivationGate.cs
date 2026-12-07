using System;

namespace VKiPT.Utilities.Shared
{
    /// <summary>
    /// Prevents repeatedly invoking a native Revit ribbon toggle when AdWindows ICommand.Execute
    /// does not update RibbonToggleButton.IsChecked as a physical click would.
    /// The latch is scoped to one visible contextual pipe-tab/button pair.
    /// </summary>
    public sealed class InheritElevationActivationGate
    {
        string _context;
        bool _activationIssued;

        public bool ShouldInvoke(string context, bool isChecked, bool isEnabled, bool isVisible)
        {
            if (string.IsNullOrWhiteSpace(context) || !isEnabled || !isVisible)
            {
                Reset();
                return false;
            }

            if (!string.Equals(_context, context, StringComparison.Ordinal))
            {
                _context = context;
                _activationIssued = false;
            }

            if (isChecked)
            {
                _activationIssued = true;
                return false;
            }

            return !_activationIssued;
        }

        public void MarkInvoked(string context)
        {
            if (string.IsNullOrWhiteSpace(context))
            {
                Reset();
                return;
            }

            if (!string.Equals(_context, context, StringComparison.Ordinal))
            {
                _context = context;
                _activationIssued = false;
            }

            _activationIssued = true;
        }

        public void Reset()
        {
            _context = null;
            _activationIssued = false;
        }
    }
}
