using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace LocalWriter;

// Save snapshots come from confirmed input. A previously queued snapshot can still be written during preedit.
internal sealed class EditorComposition
{
    internal const string FinishInputMessage = "请先选定或取消输入法候选，再继续。";
    private TextBox? _editor;

    internal EditorComposition(Func<Guid?> currentWork, Action capture, params TextBox[] editors)
    {
        foreach (TextBox editor in editors)
        {
            editor.AddHandler(TextCompositionManager.PreviewTextInputStartEvent,
                new TextCompositionEventHandler(Begin), true);
            editor.AddHandler(TextCompositionManager.PreviewTextInputUpdateEvent,
                new TextCompositionEventHandler(Begin), true);
            editor.AddHandler(TextCompositionManager.TextInputEvent,
                new TextCompositionEventHandler(Complete), true);
        }

        void Begin(object sender, TextCompositionEventArgs e)
        {
            if (currentWork() is not null)
                _editor = (TextBox)sender;
        }

        void Complete(object sender, TextCompositionEventArgs e)
        {
            // WPF's TSF text store can replace the TextComposition object between routed events.
            if (_editor != sender)
                return;
            var editor = _editor!;
            _editor = null;
            Guid? work = currentWork();
            editor.Dispatcher.InvokeAsync(() =>
            {
                if (currentWork() == work && !IsComposing)
                    capture();
            }, DispatcherPriority.Input);
        }
    }

    internal bool IsComposing => _editor is not null;

    internal static void LoadText(TextBox editor, string text)
    {
        WorkHighlights.Clear(editor);
        editor.IsUndoEnabled = false;
        editor.Text = text;
        editor.IsUndoEnabled = true;
    }
}
