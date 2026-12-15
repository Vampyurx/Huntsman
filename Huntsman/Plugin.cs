using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Huntsman.Automation;
using Huntsman.Automation.Combat;
using Huntsman.Automation.Ipc;
using Huntsman.Data;
using Huntsman.Ui;
using RebornMaterial;

namespace Huntsman;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] public static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] public static IDataManager Data { get; private set; } = null!;
    [PluginService] public static ICommandManager Commands { get; private set; } = null!;
    [PluginService] public static IGameGui GameGui { get; private set; } = null!;
    [PluginService] public static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] public static IPluginLog Log { get; private set; } = null!;
    [PluginService] public static IFramework Framework { get; private set; } = null!;
    [PluginService] public static ICondition Condition { get; private set; } = null!;
    [PluginService] public static IClientState ClientState { get; private set; } = null!;
    [PluginService] public static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] public static ITargetManager Targets { get; private set; } = null!;
    [PluginService] public static IChatGui Chat { get; private set; } = null!;
    [PluginService] public static IAddonLifecycle AddonLifecycle { get; private set; } = null!;

    private const string CommandName = "/hunt";

    public Configuration Config { get; }

    /// <summary>Null until the background load finishes.</summary>
    public MobDatabase? Mobs { get; private set; }
    public string? LoadError { get; private set; }

    public NavmeshIpc Navmesh { get; }
    public IReadOnlyList<ICombatModule> CombatModules { get; }
    public HuntEngine Hunt { get; }
    public WorldMap Map { get; }

    private readonly WindowSystem windows = new("Huntsman");
    private readonly MainWindow mainWindow;
    private readonly WrathComboModule wrath;
    private readonly InviteDecliner inviteDecliner;

    public Plugin()
    {
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        if (Config.Version < 2)
        {
            // v2: by default only hunt mobs at or below your level.
            Config.MaxLevelsAbove = 0;
            Config.Version = 2;
            Config.Save();
        }

        M3.ElementBaseline = 0.75f;
        M3.Initialize(PluginInterface, Config);
        M3Brand.Name = "Huntsman";
        M3Brand.FallbackIcon = Dalamud.Interface.FontAwesomeIcon.Crosshairs;

        Navmesh = new NavmeshIpc(PluginInterface);
        wrath = new WrathComboModule(PluginInterface, Log);
        CombatModules =
        [
            new BossModModule(new BossModIpc(PluginInterface, Commands), Config, Log),
            wrath,
            new RotationSolverModule(new RotationSolverIpc(PluginInterface), Log),
        ];
        Hunt = new HuntEngine(this, Navmesh, new CombatController(Navmesh, CombatModules), Map = new WorldMap());

        inviteDecliner = new InviteDecliner(this, AddonLifecycle);
        mainWindow = new MainWindow(this);
        windows.AddWindow(mainWindow);

        PluginInterface.UiBuilder.Draw += DrawUi;
        PluginInterface.UiBuilder.OpenMainUi += mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi += OpenSettings;

        Commands.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open the Huntsman bestiary. /hunt stop stops a running hunt.",
        });

        Task.Run(LoadData);
    }

    private void DrawUi()
    {
        if (M3.IsInitialized)
            M3.BeginFrame();
        windows.Draw();
    }

    private void OnCommand(string command, string args)
    {
        if (args.Trim().Equals("stop", StringComparison.OrdinalIgnoreCase))
            Hunt.Stop();
        else
            mainWindow.Toggle();
    }

    public void OpenPage(string pageId) => mainWindow.Open(pageId);

    private void OpenSettings() => mainWindow.OpenSettings();

    private void LoadData()
    {
        try
        {
            var logPath = Path.Combine(PluginInterface.AssemblyLocation.Directory!.FullName, "Data", "huntinglog.json");
            var levelsPath = Path.Combine(PluginInterface.AssemblyLocation.Directory!.FullName, "Data", "moblevels.json");
            Mobs = MobDatabase.Build(Data, logPath, levelsPath, Log);
        }
        catch (Exception ex)
        {
            LoadError = ex.Message;
            Log.Error(ex, "Could not build the mob database.");
        }
    }

    public void Dispose()
    {
        Commands.RemoveHandler(CommandName);
        Hunt.Dispose();
        wrath.Dispose();
        inviteDecliner.Dispose();
        PluginInterface.UiBuilder.Draw -= DrawUi;
        PluginInterface.UiBuilder.OpenMainUi -= mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi -= OpenSettings;
        windows.RemoveAllWindows();
        mainWindow.Dispose();
        M3.Dispose();
    }
}
