using BaristaNotes.Core.Services.DTOs;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Port of Integrations/Popups/ShotFilterPopup.cs. The released popup has fixed dark chrome, so the content
// uses the AppColors.Dark tokens in both themes.
internal static class ShotFilterSheet
{
    private static readonly Color Background = Color.FromHex("#48362E");
    private static readonly Color Text = Color.FromHex("#F8F6F4");
    private static readonly Color TextSecondary = Color.FromHex("#C5BFBB");
    private static readonly Color ChipFill = Color.FromHex("#7D5A45");
    private static readonly Color ChipStroke = Color.FromHex("#5A463B");
    private static readonly string[] RatingGlyphs = ["\ue814", "\ue811", "\ue812", "\ue0ed", "\ue815"];
    private static readonly string[] RatingNames = ["Terrible", "Bad", "Average", "Good", "Excellent"];

    public static Element Body(
        ShotFilterCriteria working,
        IReadOnlyList<BeanFilterOptionDto> beans,
        IReadOnlyList<UserProfileDto> people,
        Action<Action> change,
        Action apply,
        Action clearAll,
        Action close) =>
        new VStack("filter.sheet")
        {
            Spacing = 0,
            Children =
            [
                new HStack("filter.title.row")
                {
                    Children =
                    [
                        new Spacer("filter.title.lead").Frame(width: 44, height: 44),
                        new Spacer("filter.title.gap1"),
                        Ui.Label("filter.title", "Filter Shots", 20, bold: true, color: Text),
                        new Spacer("filter.title.gap2"),
                        new Button("filter.close")
                        {
                            AccessibilityText = "Close",
                            Action = close,
                            Children = [Ui.Glyph("filter.close.icon", "\ue5cd", 24, Text).Frame(width: 44, height: 44)],
                        }.ButtonStyle(PrimitiveButtonStyle.Plain),
                    ]
                }
                .Padding(new EdgeInsets(14, 16, 6, 16)),
                new Scroll("filter.scroll")
                {
                    Spacing = 16,
                    Padding = 0,
                    BackgroundLight = "#48362E",
                    BackgroundDark = "#48362E",
                    Children =
                    [
                        Section("Beans"),
                        beans.Count == 0
                            ? Empty("filter.beans.none", "No beans with shots")
                            : Chips("filter.beans", beans.Select(b => TextChip($"filter.bean.{b.Id}", b.Name,
                                working.BeanIds.Contains(b.Id), () => change(() => Toggle(working.BeanIds, b.Id))))),
                        Section("Made For"),
                        people.Count == 0
                            ? Empty("filter.people.none", "No people with shots")
                            : Chips("filter.people", people.Select(p => TextChip($"filter.person.{p.Id}", p.Name,
                                working.MadeForIds.Contains(p.Id), () => change(() => Toggle(working.MadeForIds, p.Id))))),
                        Section("Rating"),
                        Chips("filter.ratings", Enumerable.Range(0, 5).Select(r => RatingChip(r,
                            working.Ratings.Contains(r), () => change(() => Toggle(working.Ratings, r))))),
                        new Button("filter.clear")
                        {
                            AccessibilityText = "Clear All",
                            Action = working.HasFilters ? clearAll : () => { },
                            Children =
                            [
                                Ui.Label("filter.clear.text", "Clear All", 14,
                                    color: working.HasFilters ? Ui.Accent : TextSecondary)
                                    .Frame(maxWidth: double.PositiveInfinity, minHeight: 44),
                            ]
                        }.ButtonStyle(PrimitiveButtonStyle.Plain).Padding(EdgeSet.Top, 8),
                    ]
                }
                .Padding(EdgeSet.Horizontal, 40),
                new Button("filter.apply")
                {
                    AccessibilityText = "Apply",
                    Action = apply,
                    Children =
                    [
                        Ui.Label("filter.apply.text", "Apply", 16, color: Text)
                            .Frame(maxWidth: double.PositiveInfinity, minHeight: 52)
                            .Background(Ui.Accent, Shape.RoundedRectangle(24)),
                    ]
                }.ButtonStyle(PrimitiveButtonStyle.Plain).Padding(new EdgeInsets(8, 24, 25, 24)),
            ]
        }
        .Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity, alignment: Alignment.Top)
        .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.Bottom)
        .Background(Background);

    private static void Toggle(List<int> ids, int id)
    {
        if (!ids.Remove(id))
            ids.Add(id);
    }

    private static Element Section(string title) =>
        Ui.Label($"filter.section.{title}", title, 14, bold: true, color: Text)
            .Padding(new EdgeInsets(8, 0, 4, 0))
            .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading);

    private static Element Empty(string key, string text) =>
        Ui.Label(key, text, 14, color: TextSecondary).Italic()
            .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading);

    // Released chips have Margin(0,0,8,8), so each group ends with 8pt of space.
    // Released chips sit in a wrapping FlexLayout. Next .38 removed Flow, so the app uses its own Layout.
    private static Element Chips(string key, IEnumerable<Element> chips) =>
        new CustomLayout(key) { Layout = new ChipFlowLayout(8), Children = chips.ToArray() }
            .Padding(EdgeSet.Bottom, 8)
            .Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading);

    private static Element TextChip(string key, string label, bool selected, Action toggle) =>
        Chip(key, label, selected, toggle,
            Ui.Label(key + ".text", label, 14, color: Text).Padding(EdgeSet.Horizontal, 12), 60);

    private static Element RatingChip(int rating, bool selected, Action toggle) =>
        Chip($"filter.rating.{rating}", $"Rating {rating}, {RatingNames[rating]}", selected, toggle,
            Ui.Glyph($"filter.rating.{rating}.icon", RatingGlyphs[rating], 24, Text), 56);

    private static Element Chip(string key, string accessibility, bool selected, Action toggle, Element content, double minWidth) =>
        new Button(key)
        {
            AccessibilityText = accessibility,
            AccessibilitySelected = selected,
            Action = toggle,
            Children =
            [
                content
                    .Frame(minWidth: minWidth, minHeight: 40)
                    .Background(selected ? Ui.Accent : ChipFill, Shape.RoundedRectangle(20))
                    .Overlay(Shape.RoundedRectangle(20).StrokeBorder(selected ? Ui.Accent : ChipStroke, 1))
                    .ContentShape(Shape.RoundedRectangle(20)),
            ]
        }.ButtonStyle(PrimitiveButtonStyle.Plain);
}

internal sealed record ChipFlowLayout(double Spacing) : Layout
{
    public override CGSize SizeThatFits(ProposedViewSize proposal, LayoutSubviews subviews)
    {
        var maxWidth = proposal.Width ?? double.PositiveInfinity;
        double x = 0, y = 0, row = 0, width = 0;
        foreach (var subview in subviews)
        {
            var size = subview.SizeThatFits(ProposedViewSize.Unspecified);
            if (x > 0 && x + size.Width > maxWidth) { y += row + Spacing; x = 0; row = 0; }
            x += size.Width;
            width = Math.Max(width, x);
            x += Spacing;
            row = Math.Max(row, size.Height);
        }
        return new CGSize(width, y + row);
    }

    public override void PlaceSubviews(CGRect bounds, ProposedViewSize proposal, LayoutSubviews subviews)
    {
        double x = 0, y = 0, row = 0;
        foreach (var subview in subviews)
        {
            var size = subview.SizeThatFits(ProposedViewSize.Unspecified);
            if (x > 0 && x + size.Width > bounds.Width) { y += row + Spacing; x = 0; row = 0; }
            subview.Place(new CGPoint(bounds.X + x, bounds.Y + y), UnitPoint.TopLeading, ProposedViewSize.Unspecified);
            x += size.Width + Spacing;
            row = Math.Max(row, size.Height);
        }
    }
}
