using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using SigxorCapture.Core;

namespace SigxorCapture.Toolkit.Annotation;

/// <summary>
/// 标注编辑器：维护图形列表、无限步撤销 / 重做以及离屏合成缓存。
/// 所有会改变画面或选择状态的操作都经由这里，便于统一通知界面刷新。
/// </summary>
public sealed class AnnotationEditor : IDisposable
{
    private readonly List<AnnotationShape> _shapes = new();
    private readonly UndoStack _history = new();
    private Bitmap? _source;
    private Bitmap? _composite;
    private AnnotationShape? _hidden;

    public IReadOnlyList<AnnotationShape> Shapes => _shapes;

    public UndoStack History => _history;

    public AnnotationStyle Style { get; } = new();

    public AnnotationShape? Selected { get; private set; }

    public bool CanUndo => _history.CanUndo;

    public bool CanRedo => _history.CanRedo;

    public bool HasShapes => _shapes.Count > 0;

    public int ShapeCount => _shapes.Count;

    /// <summary>源图尺寸（无源图时为 0）。</summary>
    public Size SourceSize => _source?.Size ?? Size.Empty;

    public void SetSource(Bitmap? source)
    {
        _source = source;
        _shapes.Clear();
        _history.Clear();
        Selected = null;
        _hidden = null;
        Invalidate();
    }

    /// <summary>
    /// 实时拖动 / 缩放期间把正在编辑的图形从合成缓存中暂时隐藏，
    /// 由界面层单独绘制实时预览，避免重绘整张合成图。
    /// </summary>
    public void SetHidden(AnnotationShape? shape)
    {
        if (ReferenceEquals(_hidden, shape))
            return;
        _hidden = shape;
        Invalidate();
    }

    /// <summary>取消实时拖动 / 缩放：把列表中已被原位修改的图形恢复为修改前快照。</summary>
    public void RevertShape(AnnotationShape working, AnnotationShape snapshot)
    {
        int index = _shapes.IndexOf(working);
        if (index < 0)
            return;
        _shapes[index] = snapshot;
        if (ReferenceEquals(Selected, working))
            Selected = snapshot;
        if (ReferenceEquals(_hidden, working))
            _hidden = snapshot;
        Invalidate();
    }

    /// <summary>结束对列表内图形（原地修改）的实时编辑，把修改前快照与当前结果记入撤销历史。</summary>
    public void CommitEdit(AnnotationShape working, AnnotationShape snapshot)
    {
        int index = _shapes.IndexOf(working);
        if (index < 0)
            return;
        _shapes[index] = snapshot;
        CommitReplacement(snapshot, working);
    }

    public void Invalidate()
    {
        _composite?.Dispose();
        _composite = null;
    }

    public void Select(AnnotationShape? shape)
    {
        if (ReferenceEquals(Selected, shape))
            return;
        Selected = shape;
    }

    public bool Contains(AnnotationShape shape) => _shapes.Contains(shape);

    public int IndexOf(AnnotationShape shape) => _shapes.IndexOf(shape);

    public AnnotationShape? FindAt(PointF point, float tolerance)
    {
        for (int i = _shapes.Count - 1; i >= 0; i--)
        {
            if (_shapes[i].HitTest(point, tolerance))
                return _shapes[i];
        }
        return null;
    }

    public void AddShape(AnnotationShape shape)
    {
        int index = -1;
        _history.Execute(
            redo: () =>
            {
                _shapes.Add(shape);
                index = _shapes.Count - 1;
                Selected = shape;
                Invalidate();
            },
            undo: () =>
            {
                int at = _shapes.IndexOf(shape);
                if (at >= 0)
                    _shapes.RemoveAt(at);
                if (ReferenceEquals(Selected, shape))
                    Selected = null;
                Invalidate();
            });
    }

    public void RemoveShape(AnnotationShape shape)
    {
        if (!_shapes.Contains(shape))
            return;
        int removedIndex = -1;
        _history.Execute(
            redo: () =>
            {
                removedIndex = _shapes.IndexOf(shape);
                if (removedIndex < 0)
                    return;
                _shapes.RemoveAt(removedIndex);
                if (ReferenceEquals(Selected, shape))
                    Selected = null;
                Invalidate();
            },
            undo: () =>
            {
                if (removedIndex < 0 || removedIndex > _shapes.Count)
                    return;
                _shapes.Insert(removedIndex, shape);
                Selected = shape;
                Invalidate();
            });
    }

    /// <summary>
    /// 记录一次对象级修改：<paramref name="before"/> 为修改前的快照，<paramref name="after"/> 为修改后的结果。
    /// 调用前 <paramref name="after"/> 已经替换进列表（用于正在进行的实时拖动）。
    /// </summary>
    public void CommitReplacement(AnnotationShape before, AnnotationShape after)
    {
        int index = _shapes.IndexOf(after);
        if (index < 0)
            index = _shapes.IndexOf(before);
        if (index < 0)
            return;

        bool wasSelected = ReferenceEquals(Selected, after) || ReferenceEquals(Selected, before);
        _history.Execute(
            redo: () =>
            {
                int at = _shapes.IndexOf(before);
                if (at >= 0)
                    _shapes[at] = after;
                else if (index >= 0 && index < _shapes.Count)
                    _shapes[index] = after;
                if (wasSelected || ReferenceEquals(Selected, before))
                    Selected = after;
                Invalidate();
            },
            undo: () =>
            {
                int at = _shapes.IndexOf(after);
                if (at >= 0)
                    _shapes[at] = before;
                else if (index >= 0 && index < _shapes.Count)
                    _shapes[index] = before;
                if (wasSelected || ReferenceEquals(Selected, after))
                    Selected = before;
                Invalidate();
            });
    }

    /// <summary>用修改后的副本替换原图形并记入撤销历史。</summary>
    public void ReplaceShape(AnnotationShape before, AnnotationShape after)
    {
        int index = _shapes.IndexOf(before);
        if (index < 0)
            return;
        bool wasSelected = ReferenceEquals(Selected, before);
        _shapes[index] = after;
        if (wasSelected)
            Selected = after;
        CommitReplacement(before, after);
    }

    /// <summary>修改图形样式（颜色、粗细等）并记入撤销历史。</summary>
    public bool ChangeStyle(AnnotationShape shape, Action<AnnotationStyle> change)
    {
        if (!_shapes.Contains(shape))
            return false;
        AnnotationShape before = shape.Clone();
        AnnotationShape after = shape.Clone();
        change(after.Style);
        ReplaceShape(shape, after);
        return true;
    }

    public bool Undo()
    {
        if (!_history.Undo())
            return false;
        EnsureSelectionValid();
        Invalidate();
        return true;
    }

    public bool Redo()
    {
        if (!_history.Redo())
            return false;
        EnsureSelectionValid();
        Invalidate();
        return true;
    }

    private void EnsureSelectionValid()
    {
        if (Selected != null && !_shapes.Contains(Selected))
            Selected = null;
    }

    public Bitmap? GetComposite()
    {
        if (_source == null)
            return null;
        if (_composite == null)
            _composite = Render(_source, _shapes, _hidden);
        return _composite;
    }

    /// <summary>返回可交给剪贴板 / 保存 / OCR 的独立位图副本（调用方负责释放）。</summary>
    public Bitmap? CreateOutput()
    {
        Bitmap? composite = GetComposite();
        if (composite == null)
            return null;
        return composite.Clone(new Rectangle(0, 0, composite.Width, composite.Height), PixelFormat.Format32bppArgb);
    }

    /// <summary>把原图与全部标注按顺序合成到一张新位图中。</summary>
    public static Bitmap Render(Bitmap source, IReadOnlyList<AnnotationShape> shapes) =>
        Render(source, shapes, null);

    private static Bitmap Render(Bitmap source, IReadOnlyList<AnnotationShape> shapes, AnnotationShape? hidden)
    {
        var result = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(result))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.DrawImage(source, new Rectangle(0, 0, source.Width, source.Height));
            foreach (AnnotationShape shape in shapes)
            {
                if (ReferenceEquals(shape, hidden))
                    continue;
                if (shape.IsRaster)
                    shape.ApplyRaster(g, result, source);
                else
                    shape.Draw(g, source);
            }
        }
        return result;
    }

    public void Dispose()
    {
        _composite?.Dispose();
        _composite = null;
        _source = null;
        _hidden = null;
        _shapes.Clear();
        _history.Clear();
        Selected = null;
    }
}
