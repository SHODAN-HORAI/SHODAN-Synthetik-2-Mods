using System;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using FlowFire.Framework.AssetManagement;
using FlowFire.Framework.Gameplay.Actions;
using FlowFire.Framework.Gameplay.Entities;
using HarmonyLib;
using Il2CppSystem.Collections.Generic;
using UnityEngine;
using UnityEngine.Localization.Pseudo;
using UnityEngine.Localization.Tables;

namespace BreacherAutoTarget;

[BepInPlugin("com.shodan.breacherautotarget", "Breacher Auto Target", "1.0.0")]
public class Plugin : BasePlugin
{
    static ManualLogSource _log;

    public override void Load()
    {
        _log = Log;
        new Harmony("com.shodan.breacherautotarget").PatchAll(typeof(Plugin));
    }

    const int NormalChargeId = 297628353;
    const int FurtherChargeId = 1806280396;
    const int BreacherDescriptionId = 1862918511;
    const string BreacherDescriptionKey = "1862918511";
    const float AimConeHalfAngle = 45f;
    const float EnemyAimHeight = 1f;

    // The dash branch normally swaps in its own longer-range ammo. Let it resolve the normal
    // charge instead, so every branch has exactly the same speed and range.
    [HarmonyPatch(typeof(ShootAmmo), nameof(ShootAmmo.Initialize_Internal)), HarmonyPrefix]
    static void UseNormalCharge(ShootAmmo __instance)
    {
        var resource = __instance.Resource;
        if (resource != null && resource._idInDepot == FurtherChargeId)
            __instance.Resource = new DepotResourceID { _idInDepot = NormalChargeId };
    }

    [HarmonyPatch(typeof(ShootAmmo), nameof(ShootAmmo.Shoot)), HarmonyPrefix]
    static void AimAtTarget(ShootAmmo __instance, ref Vector3 direction)
    {
        try
        {
            if (__instance.Resource == null || __instance.Resource._idInDepot != NormalChargeId) return;

            var owner = __instance.EntityOwner;
            if (owner == null || !owner.IsLocalPlayer) return;
            if (!TryFindTarget(owner, direction, out var target)) return;

            var aimPoint = target.Position + Vector3.up * EnemyAimHeight;
            var toTarget = aimPoint - __instance.GetProjectilePosition();
            if (toTarget.sqrMagnitude > 0.0001f) direction = toTarget.normalized;
        }
        catch (Exception e)
        {
            _log?.LogError("Could not aim a breaching charge: " + e);
        }
    }

    static bool TryFindTarget(GameEntity owner, Vector3 aimDirection, out GameEntity best)
    {
        best = null;
        var targets = owner.TargetManager?.DetectedHostiles;
        if (targets == null) return false;

        var aim = new Vector2(aimDirection.x, aimDirection.z);
        if (aim.sqrMagnitude < 0.0001f) return false;
        aim.Normalize();

        var bestAngle = float.MaxValue;
        var bestDistance = float.MaxValue;
        for (int i = 0; i < targets.Count; i++)
        {
            var candidate = targets[i]?.Target;
            if (candidate == null || candidate == owner || !candidate.IsActive || candidate.MarkedForDestroy) continue;

            var offset = candidate.Position - owner.Position;
            var bearing = new Vector2(offset.x, offset.z);
            if (bearing.sqrMagnitude < 0.0001f) continue;

            var angle = Vector2.Angle(aim, bearing);
            if (angle > AimConeHalfAngle + 0.01f) continue;

            var distance = bearing.sqrMagnitude;
            if (angle < bestAngle - 0.01f || (Mathf.Abs(angle - bestAngle) <= 0.01f && (distance < bestDistance || (distance == bestDistance && candidate.ID < best?.ID))))
            {
                best = candidate;
                bestAngle = angle;
                bestDistance = distance;
            }
        }
        return best != null;
    }

    // This term ends by advertising the dash range bonus. Keep the rest of the description,
    // in every language, but drop that final paragraph. Patching the table entry covers both
    // the synchronous and asynchronous ways the tooltip can resolve its localized text.
    [HarmonyPatch(typeof(StringTableEntry), nameof(StringTableEntry.GetLocalizedString), new System.Type[0]), HarmonyPostfix]
    static void HideDashRangeText(StringTableEntry __instance, ref string __result) => StripDashRangeText(__instance, ref __result);

    [HarmonyPatch(typeof(StringTableEntry), nameof(StringTableEntry.GetLocalizedString),
        new[] { typeof(Il2CppSystem.IFormatProvider), typeof(IList<Il2CppSystem.Object>), typeof(PseudoLocale) }), HarmonyPostfix]
    static void HideDashRangeTextFromArguments(StringTableEntry __instance, ref string __result) => StripDashRangeText(__instance, ref __result);

    static void StripDashRangeText(StringTableEntry entry, ref string result)
    {
        if (entry == null || result == null) return;
        if (entry.KeyId != BreacherDescriptionId && entry.Key != BreacherDescriptionKey) return;

        var paragraphBreak = result.LastIndexOf("\n\n", System.StringComparison.Ordinal);
        if (paragraphBreak > 0) result = result[..paragraphBreak];
    }
}
