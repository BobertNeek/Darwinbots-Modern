using Avalonia.Controls;
using Darwinbots.Desktop.Controls;
using Darwinbots.Desktop.Core;
using Darwinbots.Desktop.Services;

namespace Darwinbots.Desktop.Views;

public sealed partial class MainWindow
{
    private string _habitat = "thermal_vent";
    private readonly Stack<(DishToolMode Kind, uint Id)> _placements = [];

    private void ResetPondTools()
    {
        Hud.ClearNotice();
        _placements.Clear();
        _pondLeague = new();
        _pondTimeline = new();
        SetDishTool(DishToolMode.None);
        Hud.CloseCell();
        Hud.BioLabAutoDirectorToggle.IsChecked = false;
        DismissFieldGuide();
        _lesson = Lesson.Inspect;
        _strainName = string.Empty;
        _population = -1;
    }

    private void SetDishTool(DishToolMode tool)
    {
        if (tool != DishToolMode.None && InMission)
        {
            Hud.Notify("Missions use the founder you designed. Edit the draft to try another strategy.");
            return;
        }
        if (tool != DishToolMode.None)
        {
            Hud.BioLabAutoDirectorToggle.IsChecked = false;
            Viewport.StopFollowing();
        }
        Viewport.PortalEntrance = null;
        Viewport.ActiveDishTool = tool;
        var hint = tool switch
        {
            DishToolMode.NutrientDropper => "Click near a swimmer to drop three food cells.",
            DishToolMode.MutagenBrush => "Click a group of cells to change their DNA.",
            DishToolMode.QuarantineBarrier => "Click to place a wall across a swimming route.",
            _ => "",
        };
        Hud.UndoPlacement.IsEnabled = _placements.Count > 0;
        Hud.ShowTool(tool, hint);
        if (tool == DishToolMode.Habitat) ChooseHabitat(_habitat);
        RefreshBrush();
        if (IsVisible) Viewport.Focus();
    }

    private void ChooseHabitat(string kind)
    {
        _habitat = kind;
        Viewport.PortalEntrance = null;
        Viewport.ActiveDishTool = kind == "portal" ? DishToolMode.Portal : DishToolMode.Habitat;
        Hud.RadiusRow.IsVisible = kind != "portal";
        Hud.UndoPlacement.IsEnabled = _placements.Count > 0;
        foreach (var b in Hud.Habitats.Children.OfType<Button>()) b.Classes.Set("active", Equals(b.Tag, kind));
        Hud.ToolHint.Text = kind switch
        {
            "portal" => "Click where cells should enter the portal.",
            "light_zone" => "Place sunlight to help plants grow.",
            "thermal_vent" => "Place a warm spring to fuel nearby cells.",
            "fluid_current" => "Place a current that pushes swimmers right.",
            "viscosity_zone" => "Place thick mud to slow down hunters.",
            _ => "Place a toxic patch to damage cells.",
        };
    }

    private void RefreshBrush()
    {
        Viewport.DishToolWorldRadius = (float)Hud.BrushRadius.Value;
        Hud.RadiusLabel.Text = Hud.BrushRadius.Value.ToString("0");
    }

    private static BiomeZoneSnapshot CreateHabitat(string kind, float[] position, float radius) => kind switch
    {
        "thermal_vent" => new(0, "Thermal vent", kind, position, radius, 0x44f97316u, EnergyPerTick: 160f),
        "fluid_current" => new(0, "Current", kind, position, radius, 0x3338bdf8u, Force: [2.2f, .3f]),
        "viscosity_zone" => new(0, "Mud", kind, position, radius, 0x44854d0eu, DragMultiplier: 4.5f),
        "toxin_pocket" => new(0, "Toxin", kind, position, radius, 0x44a855f7u, DamagePerTick: 18, WastePerTick: 8),
        _ => new(0, "Light", "light_zone", position, radius, 0x44facc15u, Intensity: 1.5f),
    };

    private async void ApplyDishTool(DishToolMode tool, float[] position)
    {
        var radius = Viewport.DishToolWorldRadius;
        var habitat = _habitat;
        var vertical = Viewport.VerticalWall;
        await EditPondAsync(async session =>
        {
            var snapshot = session.LatestSnapshot;
            switch (tool)
            {
                case DishToolMode.NutrientDropper:
                    var spawned = await session.DropNutrientPelletAsync(position, 4_000, 3);
                    if (spawned > 0)
                    {
                        Viewport.ConfirmTool(tool, position, 210);
                        BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.NutrientDrop);
                        GuideApplied(tool);
                    }
                    Hud.Notify(spawned > 0 ? $"Food released  ·  +{spawned}" : "No room for food here.");
                    break;
                case DishToolMode.MutagenBrush:
                    var hits = await session.ApplyMutagenBrushAsync(position, radius, 2);
                    if (hits > 0)
                    {
                        Viewport.ConfirmTool(tool, position, radius);
                        BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.Mutation);
                        GuideApplied(tool);
                    }
                    Hud.Notify(hits == 0 ? "Only water. Aim for a cell." : hits == 1 ? "One cell mutated" : $"{hits} cells mutated");
                    break;
                case DishToolMode.QuarantineBarrier:
                    var id = checked(snapshot.Obstacles.Select(o => o.Id).DefaultIfEmpty(0u).Max() + 1);
                    var halfWidth = vertical ? 70f : 260f;
                    var halfHeight = vertical ? 260f : 70f;
                    var wall = new ObstacleSnapshot(id,
                        [Math.Max(0f, position[0] - halfWidth), Math.Max(0f, position[1] - halfHeight)],
                        [Math.Min(snapshot.WorldSize[0], position[0] + halfWidth), Math.Min(snapshot.WorldSize[1], position[1] + halfHeight)])
                        { Color = 0xff76b6d4u, Opacity = .85f };
                    await session.AddObstacleAsync(wall);
                    _placements.Push((tool, id));
                    Viewport.ConfirmTool(tool, position, 260);
                    BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.BarrierPlaced);
                    Hud.Notify("Barrier placed");
                    break;
                case DishToolMode.Portal:
                    if (Viewport.ActiveDishTool != DishToolMode.Portal) return;
                    if (Viewport.PortalEntrance is not { } source)
                    {
                        Viewport.PortalEntrance = position;
                        Hud.ToolHint.Text = "Click the exit. Cells will travel one way.";
                        return;
                    }
                    var dx = source[0] - position[0];
                    var dy = source[1] - position[1];
                    var spacing = WorldViewport.PortalRadius * 2;
                    if (dx * dx + dy * dy < spacing * spacing)
                    {
                        Hud.Notify("Choose an exit farther from the entrance.");
                        return;
                    }
                    var portalId = checked(snapshot.Teleporters.Select(t => t.Id).DefaultIfEmpty(0u).Max() + 1);
                    await session.AddTeleporterAsync(new(portalId, source, WorldViewport.PortalRadius, position)
                    {
                        Color = 0xff84dacf, Capacity = 4, FixedPosition = true,
                    });
                    _placements.Push((tool, portalId));
                    if (Viewport.ActiveDishTool == tool) ChooseHabitat("portal");
                    Viewport.ConfirmTool(tool, position, WorldViewport.PortalRadius);
                    BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.BiomePlaced);
                    Hud.Notify("Portal linked. Cells enter at the spiral.");
                    break;
                case DishToolMode.Habitat:
                    var zone = CreateHabitat(habitat, position, radius);
                    var zoneId = await session.AddBiomeZoneAsync(zone);
                    _placements.Push((tool, zoneId));
                    Viewport.ConfirmTool(tool, position, radius);
                    BioLabAudioEngine.Shared.PlaySfx(BioLabSfxKind.BiomePlaced);
                    Hud.Notify($"{zone.Label} placed");
                    GuideApplied(tool);
                    break;
            }
        });
    }

    private Task UndoPlacementAsync() => EditPondAsync(async session =>
    {
        if (Viewport.PortalEntrance is not null)
        {
            ChooseHabitat("portal");
            return;
        }
        if (!_placements.TryPeek(out var last)) return;
        if (last.Kind == DishToolMode.Habitat)
            await session.RemoveBiomeZoneAsync(last.Id);
        else if (last.Kind == DishToolMode.Portal)
            await session.RemoveTeleporterAsync(last.Id);
        else if (session.LatestSnapshot.Obstacles.Any(o => o.Id == last.Id))
            await session.RemoveObstacleAsync(last.Id);
        _placements.Pop();
        Hud.Notify(last.Kind switch
        {
            DishToolMode.Habitat => "Habitat removed",
            DishToolMode.Portal => "Portal removed",
            _ => "Barrier removed",
        });
    });

    private async Task EditPondAsync(Func<SimulationSession, Task> edit)
    {
        if (_session is not { } session || _loadingSimulation || _navigationInFlight || _savingLastExit
            || _windowClosed || InMission || IsPauseMenuOpen || RecoveryPanel.IsVisible) return;
        var generation = _worldLoadGeneration;
        await _advanceGate.WaitAsync();
        try
        {
            if (!_windowClosed && _worldLoadGeneration == generation && _session == session && !InMission)
                await edit(session);
        }
        catch (Exception error) { Hud.Notify($"Pond unchanged. {error.Message}"); }
        finally
        {
            Hud.UndoPlacement.IsEnabled = _placements.Count > 0 || Viewport.PortalEntrance is not null;
            _advanceGate.Release();
        }
    }
}
