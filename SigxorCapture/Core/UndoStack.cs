namespace SigxorCapture.Core;

/// <summary>
/// 基于命令模式的无上限撤销 / 重做栈：每次编辑记录一对「重做 / 撤销」委托，
/// 执行新命令时清空重做分支。
/// </summary>
public sealed class UndoStack
{
    private readonly List<Entry> _undo = new();
    private readonly List<Entry> _redo = new();

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;

    /// <summary>立即执行一次编辑（<paramref name="redo"/>）并压入撤销栈。</summary>
    public void Execute(Action redo, Action undo)
    {
        ArgumentNullException.ThrowIfNull(redo);
        ArgumentNullException.ThrowIfNull(undo);
        redo();
        _undo.Add(new Entry(undo, redo));
        _redo.Clear();
    }

    /// <summary>撤销最近一次编辑；无可撤销返回 false。</summary>
    public bool Undo()
    {
        if (_undo.Count == 0)
            return false;
        Entry entry = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        entry.Undo();
        _redo.Add(entry);
        return true;
    }

    /// <summary>重做最近一次被撤销的编辑；无可重做返回 false。</summary>
    public bool Redo()
    {
        if (_redo.Count == 0)
            return false;
        Entry entry = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        entry.Redo();
        _undo.Add(entry);
        return true;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }

    private readonly record struct Entry(Action Undo, Action Redo);
}
