using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace ResourceAnalyzer
{
    /// <summary>
    /// A visual TextBlock that suppresses UI Automation peer creation so redundant dialog
    /// headings or hint lines remain visible to sighted users without interrupting screen readers.
    /// </summary>
    public class SilentTextBlock : TextBlock
    {
        protected override AutomationPeer? OnCreateAutomationPeer()
        {
            return null;
        }
    }
}
