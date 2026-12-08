using BaristaNotes.Core.Models.Enums;
using BaristaNotes.Core.Services;
using BaristaNotes.Core.Services.Workflows;
using CoreFoundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next;
using Microsoft.SwiftUI.Next.Elements;

namespace BaristaNotes.SwiftUI;

// Add or edit one piece of equipment. Port of Pages/EquipmentDetailPage.cs.
internal sealed class EquipmentDetailScreen(ServiceProvider services, Action<string?> close) : Component
{
    private static readonly (EquipmentType Type, string Label)[] TypeChoices =
    [
        (EquipmentType.Machine, "MACHINE"),
        (EquipmentType.Grinder, "GRINDER"),
        (EquipmentType.Tamper, "TAMPER"),
        (EquipmentType.PuckScreen, "PUCK SCREEN"),
        (EquipmentType.Other, "OTHER"),
    ];

    private readonly ILogger<EquipmentDetailScreen> _logger = services.GetRequiredService<ILogger<EquipmentDetailScreen>>();
    private EquipmentDraft _draft = new();
    private bool _loading;
    private bool _saving;
    private bool _confirmArchive;
    private string? _error;
    private int _generation;

    public void Open(int? id)
    {
        SetState(() =>
        {
            _generation++;
            _draft = new EquipmentDraft { EquipmentId = id };
            _error = null;
            _saving = false;
            _confirmArchive = false;
            _loading = id is > 0;
        });
        if (_loading)
            _ = LoadAsync(id!.Value, _generation);
    }

    protected override Element Body()
    {
        var editing = _draft.IsEditing;
        var title = editing ? (string.IsNullOrEmpty(_draft.Name) ? "Loading…" : _draft.Name) : "Add equipment";
        Element body = _loading
            ? new Progress("equipment.detail.loading")
            : Ui.TileScroll("equipment.detail.body", Fields());
        Element[] actions = editing
            ?
            [
                Ui.ActionTile("equipment.detail.cancel", "CANCEL", () => close(null)),
                Ui.ActionTile("equipment.detail.delete", "DELETE", () => SetState(() => _confirmArchive = true), danger: true),
                Ui.ActionTile("equipment.detail.save", _saving ? "SAVING…" : "SAVE", Save, inverted: true),
            ]
            :
            [
                Ui.ActionTile("equipment.detail.cancel", "CANCEL", () => close(null)),
                Ui.ActionTile("equipment.detail.save", _saving ? "SAVING…" : "ADD", Save, inverted: true),
            ];
        return new Alert("equipment.detail.archive")
        {
            Title = "Archive Equipment?",
            Message = $"Are you sure you want to archive '{_draft.Name}'? This action cannot be undone.",
            IsPresented = _confirmArchive,
            Actions =
            [
                new DialogAction { Identifier = "archive", Title = "Archive", Role = "destructive" },
                new DialogAction { Identifier = "cancel", Title = "Cancel", Role = "cancel" },
            ],
            Selected = id => { SetState(() => _confirmArchive = false); if (id == "archive") _ = ArchiveAsync(); },
            Dismissed = _ => SetState(() => _confirmArchive = false),
            Children =
            [
                Ui.Page("equipment.detail.page",
                    Ui.HeaderTile("equipment.detail.header", editing ? "Edit equipment" : "New equipment", title, Ui.HeaderTitleSize(title)),
                    body,
                    Ui.NavRow("equipment.detail.actions", actions), sideOutline: false)
                .IgnoresSafeArea(SafeAreaRegions.Container, EdgeSet.Bottom),
            ],
        };
    }

    private IEnumerable<Element> Fields()
    {
        // A focused field commits its text through Changed when it leaves the screen. Bind to this draft so that
        // a late commit cannot write into the next draft after Open().
        var draft = _draft;
        yield return Ui.FieldTile("equipment.detail.name", "Name", _draft.Name, "Equipment name", text => SetState(() => draft.Name = text));
        yield return TypeTile();
        yield return Ui.NotesTile("equipment.detail.notes", "Notes", _draft.Notes, "Additional details", text => SetState(() => draft.Notes = text));
        // Released grid row 3 stays as a zero-height tile without an error; RowSpacing(1) still draws its divider.
        yield return _error is not null
            ? Ui.ErrorTile("equipment.detail.error", _error)
            : new Spacer("equipment.detail.empty3").Frame(height: 0);
    }

    private Element TypeTile()
    {
        Element Chip(int index)
        {
            var (type, label) = TypeChoices[index];
            var selected = _draft.SelectedType == type;
            return new Button($"equipment.detail.type.{type}")
            {
                AccessibilityText = label,
                AccessibilitySelected = selected,
                Action = () => SetState(() => _draft.SelectedType = type),
                Children =
                [
                    Ui.Label($"equipment.detail.type.{type}.text", label, 11, bold: true, color: selected ? Ui.Surface : Ui.TextPrimary).Tracking(1.5).LineLimit(1)
                        .Padding(EdgeSet.Horizontal, 8)
                        .Frame(maxWidth: double.PositiveInfinity, minHeight: 44)
                        .Background(selected ? Ui.TextPrimary : Ui.SurfaceVariant)
                        .ContentShape(Shape.Rectangle)
                ]
            }.ButtonStyle(PrimitiveButtonStyle.Plain);
        }

        // Released grid: three columns, the second row has two chips and one empty cell.
        return new VStack("equipment.detail.type")
        {
            Alignment = HorizontalAlignment.Leading,
            Spacing = 10,
            Children =
            [
                Ui.Caps("equipment.detail.type.label", "Type"),
                new VStack("equipment.detail.type.grid")
                {
                    Spacing = 8,
                    Children =
                    [
                        new HStack("equipment.detail.type.row1") { Spacing = 8, Children = [Chip(0), Chip(1), Chip(2)] },
                        new HStack("equipment.detail.type.row2") { Spacing = 8, Children = [Chip(3), Chip(4), Ui.Label("equipment.detail.type.empty", "", 11).Frame(maxWidth: double.PositiveInfinity, minHeight: 44)] },
                    ]
                },
            ]
        }.Padding(new EdgeInsets(14, 16, 16, 16)).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.TopLeading).Background(Ui.Surface);
    }

    private void Save()
    {
        if (_saving)
            return;
        if (_draft.ValidationError is { } error)
        {
            SetState(() => _error = error);
            return;
        }
        SetState(() => { _saving = true; _error = null; });
        _ = SaveAsync(_generation);
    }

    private async Task SaveAsync(int generation)
    {
        var message = _draft.IsEditing ? $"'{_draft.Name}' updated" : $"'{_draft.Name}' created";
        string? error = null;
        try
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<EquipmentWorkflow>().SaveAsync(_draft);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save equipment");
            error = $"Failed to save: {ex.Message}";
        }
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (generation != _generation)
                return;
            if (error is null)
                close(message);
            else
                SetState(() => { _saving = false; _error = error; });
        });
    }

    private async Task ArchiveAsync()
    {
        var id = _draft.EquipmentId!.Value;
        var name = _draft.Name;
        string? error = null;
        try
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<EquipmentWorkflow>().ArchiveAsync(id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to archive equipment {EquipmentId}", id);
            error = $"Failed to archive: {ex.Message}";
        }
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (error is null)
                close($"'{name}' archived");
            else
                SetState(() => _error = error);
        });
    }

    private async Task LoadAsync(int id, int generation)
    {
        string? error = null;
        var draft = new EquipmentDraft { EquipmentId = id };
        try
        {
            await using var scope = services.CreateAsyncScope();
            var equipment = await scope.ServiceProvider.GetRequiredService<IEquipmentService>().GetEquipmentByIdAsync(id);
            if (equipment is null)
                error = "Equipment not found";
            else
                draft.ApplyLoadedData(equipment);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load equipment {EquipmentId}", id);
            error = $"Failed to load equipment: {ex.Message}";
        }
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            if (generation != _generation)
                return;
            SetState(() => { _draft = draft; _error = error; _loading = false; });
        });
    }
}
