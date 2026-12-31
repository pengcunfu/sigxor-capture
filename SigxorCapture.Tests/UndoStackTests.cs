using System.Globalization;
using SigxorCapture.Core;

namespace SigxorCapture.Tests;

/// <summary>命令模式撤销 / 重做栈。</summary>
public sealed class UndoStackTests
{
    [Fact]
    public void ExecuteAppliesAndUndoRedoRoundTrips()
    {
        var stack = new UndoStack();
        var log = new List<string>();

        stack.Execute(() => log.Add("add"), () => log.Remove("add"));
        stack.Execute(() => log.Add("move"), () => log.Remove("move"));

        Assert.True(stack.CanUndo);
        Assert.False(stack.CanRedo);
        Assert.Equal(2, stack.UndoCount);

        Assert.True(stack.Undo());
        Assert.Equal(new[] { "add" }, log);
        Assert.True(stack.CanRedo);

        Assert.True(stack.Redo());
        Assert.Equal(new[] { "add", "move" }, log);
        Assert.False(stack.CanRedo);
    }

    [Fact]
    public void ExecuteClearsRedoBranch()
    {
        var stack = new UndoStack();
        var value = 0;
        stack.Execute(() => value = 1, () => value = 0);
        stack.Undo();

        stack.Execute(() => value = 2, () => value = 0);

        Assert.False(stack.CanRedo);
        Assert.Equal(2, value);
        Assert.Equal(1, stack.UndoCount);
    }

    [Fact]
    public void UndoRedoAreNoOpsWhenEmpty()
    {
        var stack = new UndoStack();

        Assert.False(stack.Undo());
        Assert.False(stack.Redo());
        stack.Clear();
        Assert.False(stack.CanUndo);
        Assert.False(stack.CanRedo);
    }

    [Fact]
    public void StackSupportsUnlimitedDepth()
    {
        var stack = new UndoStack();
        int count = 0;
        for (int i = 0; i < 250; i++)
            stack.Execute(() => count++, () => count--);

        Assert.Equal(250, stack.UndoCount);
        for (int i = 0; i < 250; i++)
            Assert.True(stack.Undo());
        Assert.Equal(0, count);
        Assert.False(stack.Undo());
        Assert.Equal("0", count.ToString(CultureInfo.InvariantCulture));
    }
}
