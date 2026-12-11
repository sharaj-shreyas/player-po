using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace PlayerPo.UI;

/// <summary>
/// A wrap panel that only creates the cards that are on screen (plus one row either side).
/// All cards are the same size, so the scroll height can be worked out from the item count alone.
/// With tens of thousands of items, the library still opens and scrolls instantly.
/// </summary>
public sealed class VirtualizingWrapPanel : VirtualizingPanel, IScrollInfo
{
    private const double WheelStep = 120;
    private const double LineStep = 40;

    private Size _itemSize = Size.Empty;
    private Size _extent;
    private Size _viewport;
    private Point _offset;

    // ---------- Layout ----------

    protected override Size MeasureOverride(Size availableSize)
    {
        ItemsControl? owner = ItemsControl.GetItemsOwner(this);
        int count = owner?.Items.Count ?? 0;
        IItemContainerGenerator generator = ItemContainerGenerator;

        double width = double.IsInfinity(availableSize.Width) ? 1200 : availableSize.Width;
        double height = double.IsInfinity(availableSize.Height) ? 800 : availableSize.Height;

        if (count == 0)
        {
            RemoveInternalChildRange(0, InternalChildren.Count);
            UpdateScrollInfo(new Size(width, height), new Size(width, 0));
            return new Size(width, height);
        }

        if (_itemSize.IsEmpty) _itemSize = MeasureFirstItem(generator);

        int perRow = PerRow(width);
        int rows = (int)Math.Ceiling(count / (double)perRow);
        UpdateScrollInfo(new Size(width, height), new Size(width, rows * _itemSize.Height));

        // Visible rows, plus one row above and below so scrolling doesn't show gaps.
        int firstRow = Math.Max(0, (int)Math.Floor(_offset.Y / _itemSize.Height) - 1);
        int lastRow = (int)Math.Ceiling((_offset.Y + height) / _itemSize.Height);
        int firstIndex = Math.Min(count - 1, firstRow * perRow);
        int lastIndex = Math.Min(count - 1, (lastRow + 1) * perRow - 1);

        CleanUp(firstIndex, lastIndex, generator);

        double tallest = 0;
        GeneratorPosition start = generator.GeneratorPositionFromIndex(firstIndex);
        int childIndex = start.Offset == 0 ? start.Index : start.Index + 1;
        using (generator.StartAt(start, GeneratorDirection.Forward, allowStartAtRealizedItem: true))
        {
            for (int index = firstIndex; index <= lastIndex; index++, childIndex++)
            {
                var child = (UIElement)generator.GenerateNext(out bool isNew);
                if (isNew)
                {
                    if (childIndex >= InternalChildren.Count) AddInternalChild(child);
                    else InsertInternalChild(childIndex, child);
                    generator.PrepareItemContainer(child);
                }
                child.Measure(new Size(_itemSize.Width, double.PositiveInfinity));
                tallest = Math.Max(tallest, child.DesiredSize.Height);
            }
        }

        // A theme with a taller font makes cards taller: grow the row height and lay out again.
        if (tallest > _itemSize.Height + 0.5)
        {
            _itemSize = new Size(_itemSize.Width, tallest);
            InvalidateMeasure();
        }

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        IItemContainerGenerator generator = ItemContainerGenerator;
        int perRow = PerRow(finalSize.Width);

        for (int i = 0; i < InternalChildren.Count; i++)
        {
            int index = generator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            if (index < 0) continue;
            int row = index / perRow, column = index % perRow;
            InternalChildren[i].Arrange(new Rect(
                column * _itemSize.Width,
                row * _itemSize.Height - _offset.Y,
                _itemSize.Width,
                _itemSize.Height));
        }
        return finalSize;
    }

    private Size MeasureFirstItem(IItemContainerGenerator generator)
    {
        GeneratorPosition position = generator.GeneratorPositionFromIndex(0);
        using (generator.StartAt(position, GeneratorDirection.Forward, allowStartAtRealizedItem: true))
        {
            var child = (UIElement)generator.GenerateNext(out bool isNew);
            if (isNew)
            {
                InsertInternalChild(0, child);
                generator.PrepareItemContainer(child);
            }
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Size size = child.DesiredSize;
            return size.Width > 0 && size.Height > 0 ? size : new Size(272, 240);
        }
    }

    private int PerRow(double width) => Math.Max(1, (int)Math.Floor(width / Math.Max(1, _itemSize.Width)));

    /// <summary>Removes cards that scrolled well out of view.</summary>
    private void CleanUp(int firstIndex, int lastIndex, IItemContainerGenerator generator)
    {
        for (int i = InternalChildren.Count - 1; i >= 0; i--)
        {
            var position = new GeneratorPosition(i, 0);
            int index = generator.IndexFromGeneratorPosition(position);
            if (index >= firstIndex && index <= lastIndex) continue;
            generator.Remove(position, 1);
            RemoveInternalChildRange(i, 1);
        }
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Remove:
            case NotifyCollectionChangedAction.Replace:
            case NotifyCollectionChangedAction.Move:
                RemoveInternalChildRange(args.Position.Index, args.ItemUICount);
                break;
        }
        InvalidateMeasure();
    }

    /// <summary>Used by ListBox.ScrollIntoView and keyboard navigation.</summary>
    protected override void BringIndexIntoView(int index)
    {
        if (_itemSize.IsEmpty || index < 0) return;
        int row = index / PerRow(_viewport.Width);
        double top = row * _itemSize.Height, bottom = top + _itemSize.Height;
        if (top < _offset.Y) SetVerticalOffset(top);
        else if (bottom > _offset.Y + _viewport.Height) SetVerticalOffset(bottom - _viewport.Height);
    }

    // ---------- IScrollInfo ----------

    private void UpdateScrollInfo(Size viewport, Size extent)
    {
        bool changed = viewport != _viewport || extent != _extent;
        _viewport = viewport;
        _extent = extent;
        double maxOffset = Math.Max(0, _extent.Height - _viewport.Height);
        if (_offset.Y > maxOffset)
        {
            _offset.Y = maxOffset;
            changed = true;
        }
        if (changed) ScrollOwner?.InvalidateScrollInfo();
    }

    public bool CanHorizontallyScroll { get; set; }
    public bool CanVerticallyScroll { get; set; }
    public double ExtentWidth => _extent.Width;
    public double ExtentHeight => _extent.Height;
    public double ViewportWidth => _viewport.Width;
    public double ViewportHeight => _viewport.Height;
    public double HorizontalOffset => 0;
    public double VerticalOffset => _offset.Y;
    public ScrollViewer? ScrollOwner { get; set; }

    public void LineUp() => SetVerticalOffset(_offset.Y - LineStep);
    public void LineDown() => SetVerticalOffset(_offset.Y + LineStep);
    public void PageUp() => SetVerticalOffset(_offset.Y - _viewport.Height);
    public void PageDown() => SetVerticalOffset(_offset.Y + _viewport.Height);
    public void MouseWheelUp() => SetVerticalOffset(_offset.Y - WheelStep);
    public void MouseWheelDown() => SetVerticalOffset(_offset.Y + WheelStep);
    public void LineLeft() { }
    public void LineRight() { }
    public void PageLeft() { }
    public void PageRight() { }
    public void MouseWheelLeft() { }
    public void MouseWheelRight() { }
    public void SetHorizontalOffset(double offset) { }

    public void SetVerticalOffset(double offset)
    {
        offset = Math.Clamp(offset, 0, Math.Max(0, _extent.Height - _viewport.Height));
        if (Math.Abs(offset - _offset.Y) < 0.5) return;
        _offset.Y = offset;
        ScrollOwner?.InvalidateScrollInfo();
        InvalidateMeasure();
    }

    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        // Keyboard focus moved to a card: scroll so its whole row shows.
        if (visual is UIElement element && InternalChildren.Contains(element))
        {
            int index = ItemContainerGenerator.IndexFromGeneratorPosition(
                new GeneratorPosition(InternalChildren.IndexOf(element), 0));
            if (index >= 0) BringIndexIntoView(index);
        }
        return rectangle;
    }
}
