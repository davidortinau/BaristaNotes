using BaristaNotes.Core.Services;
using BaristaNotes.Core.Services.DTOs;
using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Beans list with an origin map. A pin tap filters the list; the detail page edits one bean.
internal sealed class BeansScreen(ServiceProvider services) : Component
{
    private readonly ILogger<BeansScreen> _logger = services.GetRequiredService<ILogger<BeansScreen>>();
    private List<BeanDto>? _beans;
    private BeanOriginMapData? _origins;
    private string _place = "";
    private string _error = "";
    private BeanDraft? _draft;
    private bool _saving;

    private const string BackgroundLight = "#D2BCA5";
    private const string BackgroundDark = "#48362E";

    protected override Element Body() => new Navigation("beans.navigation")
    {
        Title = "Beans",
        Children = [new Form("beans.form")
        {
            Title = "Beans",
            BackgroundLight = BackgroundLight,
            BackgroundDark = BackgroundDark,
            Children = Rows()
        }.NavigationTitle("Beans")],
        Destination = _draft is { } draft ? Detail(draft) : null,
        Dismissed = _ => _draft = null
    };

    private Element[] Rows()
    {
        if (_beans is null || _origins is null)
            return [new Text("beans.loading") { Value = _error.Length > 0 ? _error : "Loading beans..." }];
        var places = _origins.Places;
        var selected = places.FirstOrDefault(place => place.Id == _place);
        var visible = selected is null ? _beans : _origins.BeansForPlaces([selected.Id]);
        var rows = new List<Element>();
        if (_error.Length > 0)
            rows.Add(new Text("beans.error") { Value = _error });
        rows.Add(new Section("beans.origins")
        {
            Title = "Origins",
            Children =
            [
                new Map("beans.map")
                {
                    Pins = places.Select(place => new MapPin
                    {
                        Identifier = place.Id,
                        Title = $"{place.Label} ({place.Beans.Count})",
                        Latitude = place.Location.Latitude,
                        Longitude = place.Location.Longitude
                    }).ToArray(),
                    SelectedId = _place,
                    // The camera is applied again only when this token changes: refit when the pin set changes.
                    ResetToken = string.Join(",", places.Select(place => place.Id)),
                    CenterLatitude = Center(places.Select(p => p.Location.Latitude), 15),
                    CenterLongitude = Center(places.Select(p => p.Location.Longitude), 0),
                    LatitudeSpan = Span(places.Select(p => p.Location.Latitude), 170),
                    LongitudeSpan = Span(places.Select(p => p.Location.Longitude), 360),
                    Height = 260,
                    AccessibilityText = "Bean origin map",
                    PinTapped = id => _place = id.Length == 0 || id == _place ? "" : id
                },
                new Text("beans.filter") { Value = selected is null
                    ? $"{_origins.MappedBeans.Count} mapped, {_origins.UnmappedBeans.Count} unmapped. Select a pin to filter."
                    : $"Origin: {selected.Label} ({visible.Count})" }.Font(Font.Caption),
                .. selected is null
                    ? Array.Empty<Element>()
                    : [new Button("beans.filter.clear") { Title = "Clear filter", SystemImage = "xmark.circle", Action = () => _place = "" }]
            ]
        });
        rows.Add(new Section("beans.list")
        {
            Title = selected is null ? "All beans" : "Filtered beans",
            Children =
            [
                new Button("beans.add") { Title = "Add bean", SystemImage = "plus", Action = () => _draft = new BeanDraft() },
                .. visible.OrderBy(bean => bean.Name, StringComparer.OrdinalIgnoreCase).Select(BeanRow)
            ]
        });
        return rows.ToArray();
    }

    private Element BeanRow(BeanDto bean) => new Button($"bean.{bean.Id}")
    {
        Action = () => _draft = BeanDraft.From(bean),
        Children = [new VStack($"bean.{bean.Id}.body")
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 4,
            Children =
            [
                new Text($"bean.{bean.Id}.name") { Value = bean.Name }.Font(Font.Headline),
                new Text($"bean.{bean.Id}.subtitle") { Value = string.Join(" / ",
                    new[] { bean.Roaster, bean.Origin }.Where(value => !string.IsNullOrWhiteSpace(value))) }.Font(Font.Caption)
            ]
        }]
    };

    private Element Detail(BeanDraft draft) => new Form($"bean.detail.{draft.Id?.ToString() ?? "new"}")
    {
        BackgroundLight = BackgroundLight,
        BackgroundDark = BackgroundDark,
        Children =
        [
            new Section("bean.fields")
            {
                Children =
                [
                    Field("bean.name", "Name", draft.Name, value => draft.Name = value),
                    Field("bean.roaster", "Roaster", draft.Roaster, value => draft.Roaster = value),
                    Field("bean.origin", "Origin", draft.Origin, value => draft.Origin = value),
                    Field("bean.notes", "Notes", draft.Notes, value => draft.Notes = value)
                ]
            },
            new Text("bean.status") { Value = draft.Message },
            new Button("bean.save") { Title = "Save bean", Action = () => Save(draft) }
        ]
    }.NavigationTitle(draft.Id.HasValue ? "Edit bean" : "New bean");

    private static Element Field(string key, string title, string value, Action<string> changed) =>
        new HStack($"{key}.row") { Children =
        [
            new Text($"{key}.label") { Value = title },
            new TextField(key) { Placeholder = title, Value = value, Changed = changed, AccessibilityText = title }
                .Frame(minHeight: 44)
        ]};

    public void Load() => Run(async provider =>
        await provider.GetRequiredService<IBeanService>().GetAllActiveBeansAsync(),
        beans => { _beans = beans; _origins = new BeanOriginMapData(beans); _error = ""; },
        error => _error = $"Could not load beans: {error.Message}");

    private void Save(BeanDraft draft)
    {
        if (_saving)
            return;
        if (string.IsNullOrWhiteSpace(draft.Name))
        {
            draft.Message = "Enter a bean name.";
            return;
        }
        _saving = true;
        draft.Message = "Saving...";
        var copy = draft with { };
        Run(async provider =>
        {
            var beans = provider.GetRequiredService<IBeanService>();
            if (copy.Id is int id)
                await beans.UpdateBeanAsync(id, new UpdateBeanDto
                {
                    Name = copy.Name.Trim(), Roaster = Optional(copy.Roaster),
                    Origin = Optional(copy.Origin), Notes = Optional(copy.Notes)
                });
            else
            {
                var created = await beans.CreateBeanAsync(new CreateBeanDto
                {
                    Name = copy.Name.Trim(), Roaster = Optional(copy.Roaster),
                    Origin = Optional(copy.Origin), Notes = Optional(copy.Notes)
                });
                if (!created.Success)
                    throw new InvalidOperationException(created.ErrorMessage ?? created.Message);
            }
            return await beans.GetAllActiveBeansAsync();
        }, list =>
        {
            _saving = false;
            _beans = list;
            _origins = new BeanOriginMapData(list);
            if (_origins.Places.All(place => place.Id != _place))
                _place = "";
            if (ReferenceEquals(_draft, draft))
                _draft = null;
            _logger.LogInformation("Saved bean {BeanName}", copy.Name);
        }, error =>
        {
            _saving = false;
            draft.Message = $"Could not save bean: {error.Message}";
        });
    }

    private static string? Optional(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static double Center(IEnumerable<double> values, double fallback)
    {
        var list = values.ToArray();
        return list.Length == 0 ? fallback : (list.Min() + list.Max()) / 2;
    }

    private static double Span(IEnumerable<double> values, double maximum)
    {
        var list = values.ToArray();
        return list.Length == 0 ? maximum : Math.Clamp((list.Max() - list.Min()) * 1.6, 30, maximum);
    }

    private void Run<T>(Func<IServiceProvider, Task<T>> work, Action<T> success, Action<Exception> failure)
    {
        _ = ExecuteAsync();
        async Task ExecuteAsync()
        {
            try
            {
                await using var scope = services.CreateAsyncScope();
                var result = await Task.Run(() => work(scope.ServiceProvider)).ConfigureAwait(false);
                DispatchQueue.MainQueue.DispatchAsync(() => SetState(() => success(result)));
            }
            catch (Exception error)
            {
                _logger.LogError(error, "Bean operation failed");
                DispatchQueue.MainQueue.DispatchAsync(() => SetState(() => failure(error)));
            }
        }
    }

    private sealed record BeanDraft
    {
        public int? Id { get; init; }
        public string Name { get; set; } = "";
        public string Roaster { get; set; } = "";
        public string Origin { get; set; } = "";
        public string Notes { get; set; } = "";
        public string Message { get; set; } = "";

        public static BeanDraft From(BeanDto bean) => new()
        {
            Id = bean.Id, Name = bean.Name, Roaster = bean.Roaster ?? "",
            Origin = bean.Origin ?? "", Notes = bean.Notes ?? ""
        };
    }
}
