// The approach (watch the yes/no prompt, confirm it is a party invite from the inviter's name, wait a random
// moment, press No, optionally reply) follows Auto FATE Grind's PartyInviteWatcher.

using System;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using Lumina.Excel.Sheets;

namespace Huntsman.Automation;

/// <summary>While a hunt runs, declines party invites after a random delay, with an optional reply.</summary>
public sealed unsafe class InviteDecliner : IDisposable
{
    private readonly Plugin plugin;
    private readonly IAddonLifecycle lifecycle;
    private readonly Random rng = new();

    private nint pendingAddon;
    private string pendingName = string.Empty;
    private ushort pendingWorld;
    private DateTime declineAt;

    public InviteDecliner(Plugin plugin, IAddonLifecycle lifecycle)
    {
        this.plugin = plugin;
        this.lifecycle = lifecycle;
        lifecycle.RegisterListener(AddonEvent.PostSetup, "SelectYesno", OnYesNo);
        Plugin.Framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        lifecycle.UnregisterListener(AddonEvent.PostSetup, "SelectYesno", OnYesNo);
        Plugin.Framework.Update -= OnUpdate;
    }

    private bool Active => plugin.Config.DeclinePartyInvites && plugin.Hunt.Running;

    private void OnYesNo(AddonEvent type, AddonArgs args)
    {
        if (!Active)
            return;
        var addon = (AddonSelectYesno*)args.Addon.Address;
        var invite = InfoProxyPartyInvite.Instance();
        if (addon == null || invite == null || addon->PromptText == null)
            return;

        // Only a prompt naming the person who just invited us counts; teleport or other confirmations are left alone.
        var name = invite->InviterName.ToString();
        var prompt = addon->PromptText->NodeText.ToString();
        if (name.Length == 0 || !prompt.Contains(name, StringComparison.Ordinal))
            return;

        var min = Math.Min(plugin.Config.DeclineDelayMin, plugin.Config.DeclineDelayMax);
        var max = Math.Max(plugin.Config.DeclineDelayMin, plugin.Config.DeclineDelayMax);
        pendingAddon = (nint)addon;
        pendingName = name;
        pendingWorld = invite->InviterWorldId;
        declineAt = DateTime.Now.AddSeconds(min + (max - min) * rng.NextDouble());
    }

    private void OnUpdate(IFramework _)
    {
        if (pendingAddon == 0 || DateTime.Now < declineAt)
            return;

        var target = pendingAddon;
        pendingAddon = 0;
        var addon = Plugin.GameGui.GetAddonByName("SelectYesno");
        if (addon.Address != target || !addon.IsVisible)
            return;                                         // they answered it themselves, or it closed

        ((AddonSelectYesno*)target)->FireCallbackInt(1);    // 1 = No
        Plugin.Log.Information($"Declined a party invite from {pendingName}.");

        var reply = plugin.Config.DeclineReply.Trim();
        if (plugin.Config.DeclineReplyEnabled && reply.Length > 0)
            SendReply(reply);
    }

    private void SendReply(string message)
    {
        var world = Plugin.Data.GetExcelSheet<World>().TryGetRow(pendingWorld, out var w) ? w.Name.ExtractText() : string.Empty;
        var text = message.StartsWith('/') ? message : $"/tell {pendingName}@{world} {message}";
        text = text.Replace("{name}", pendingName).Replace("{world}", world);
        if (text.Length > 400)
            return;
        var str = Utf8String.FromString(text);
        UIModule.Instance()->ProcessChatBoxEntry(str);
        str->Dtor(true);
    }
}
