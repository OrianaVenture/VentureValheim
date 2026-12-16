using BepInEx;
using HarmonyLib;
using Jotunn;
using System.Collections;
using System.Collections.Generic;
using System.Reflection.Emit;
using UnityEngine;

namespace VentureValheim.Progression;

public partial class KeyManager
{
    public const string ZDOVar_SPAWNKEY = "VV_WAP_ReqKey";

    [HarmonyPatch(typeof(Character), nameof(Character.Awake))]
    private static class Patch_Character_Awake
    {
        private static void Postfix(Character __instance)
        {
            if (!ProgressionAPI.IsInTheMainScene())
            {
                return;
            }

            ProgressionSpawnWatcher watcher = __instance.gameObject.GetOrAddComponent<ProgressionSpawnWatcher>();
        }
    }

    [HarmonyPatch(typeof(SpawnSystem), nameof(SpawnSystem.Spawn))]
    public static class Patch_SpawnSystem_Spawn
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            return new CodeMatcher(instructions)
                .MatchForward(useEnd: true,
                    new CodeMatch(OpCodes.Ldarg_1),
                    new CodeMatch(OpCodes.Ldfld,
                        AccessTools.Field(typeof(SpawnSystem.SpawnData), nameof(SpawnSystem.SpawnData.m_prefab))),
                    new CodeMatch(OpCodes.Ldarg_2),
                    new CodeMatch(OpCodes.Call),
                    new CodeMatch(OpCodes.Call), // Cannot match method here when writing
                    new CodeMatch(OpCodes.Stloc_0))
                .ThrowIfInvalid("Could not patch SpawnSystem.Spawn")
                .Advance(1)
                .InsertAndAdvance(new CodeInstruction(OpCodes.Ldloc_0)) // gameObject
                .InsertAndAdvance(new CodeInstruction(OpCodes.Ldarg_1)) // critter
                .InsertAndAdvance(new CodeInstruction(OpCodes.Ldfld,
                    AccessTools.Field(typeof(SpawnSystem.SpawnData), nameof(SpawnSystem.SpawnData.m_requiredGlobalKey))))
                .InsertAndAdvance(Transpilers.EmitDelegate(AddWatcher))
                .InstructionEnumeration();
        }

        private static void AddWatcher(GameObject creature, string requiredKey)
        {
            if (creature != null && !requiredKey.IsNullOrWhiteSpace())
            {
                ProgressionSpawnWatcher watcher = creature.GetOrAddComponent<ProgressionSpawnWatcher>();
                watcher.RequiredKey = requiredKey;
            }
        }
    }
}

/// <summary>
/// Destroy high level spawns if the hosting player does not have the appropriate keys.
/// </summary>
public class ProgressionSpawnWatcher : MonoBehaviour
{
    public string RequiredKey;
    IEnumerator checkerCoroutine;

    public void Start()
    {
        checkerCoroutine = WaitForCheck();
        StartCoroutine(checkerCoroutine);
    }

    public IEnumerator WaitForCheck()
    {
        yield return new WaitForSeconds(5);
        yield return null;

        Character character = gameObject.GetComponent<Character>();
        if (character == null || !character.m_nview.IsValid() || !character.TryGetComponent<MonsterAI>(out MonsterAI ai))
        {
            yield break;
        }

        int tries = 0;

        while (!character.m_nview.IsOwner())
        {
            tries++;

            if (tries > 100)
            {
                yield break;
            }

            yield return new WaitForSeconds(1);
        }

        if (RequiredKey == null)
        {
            // This was loaded, not freshly spawned, grab key from zdo storage.
            RequiredKey = character.m_nview.GetZDO().GetString(KeyManager.ZDOVar_SPAWNKEY);
        }

        if (RequiredKey.IsNullOrWhiteSpace())
        {
            yield break;
        }

        if (!KeyManager.Instance.HasKey(RequiredKey))
        {
            ProgressionPlugin.VentureProgressionLogger.LogDebug(
                $"Destroying high level spawn: {character.name}");
            ai.MoveAwayAndDespawn(0f, false);
        }
        else
        {
            // Record key for future
            character.m_nview.GetZDO().Set(KeyManager.ZDOVar_SPAWNKEY, RequiredKey);
        }

        yield return null;
        Destroy(this);
    }

    public void OnDestroy()
    {
        if (checkerCoroutine != null)
        {
            StopCoroutine(checkerCoroutine);
        }
    }
}
