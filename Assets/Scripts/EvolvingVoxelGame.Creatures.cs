using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;

public sealed partial class EvolvingVoxelGame
{
    private enum CreatureReferenceKind
    {
        None,
        Lupine,
        Tusk,
        Antler,
        Brute,
        Stalker,
        Warden,
        Crawler,
        Flamewing,
        Frostwing
    }

    private readonly struct CreatureReferenceProfile
    {
        public readonly CreatureReferenceKind Kind;
        public readonly ScenicMonsterArchetype Archetype;
        public readonly string Label;
        public readonly string Query;
        public readonly string SpawnMessage;

        public CreatureReferenceProfile(CreatureReferenceKind kind, ScenicMonsterArchetype archetype, string label, string query, string spawnMessage)
        {
            Kind = kind;
            Archetype = archetype;
            Label = label;
            Query = query;
            SpawnMessage = spawnMessage;
        }
    }

    private const float CreatureReferenceRefreshInterval = 43f;
    private const float CreatureReferenceRetryDelay = 10f;

    private static readonly CreatureReferenceProfile[] CreatureReferenceProfiles =
    {
        new CreatureReferenceProfile(CreatureReferenceKind.Lupine, ScenicMonsterArchetype.Lupine, "狼影怪", "wolf standing filetype:bitmap", "演化：一只参考狼类照片塑形的狼影怪加入了地表巡游。"),
        new CreatureReferenceProfile(CreatureReferenceKind.Tusk, ScenicMonsterArchetype.Tusk, "獠牙兽", "wild boar standing filetype:bitmap", "演化：一只参考野猪照片塑形的獠牙兽开始在道路边徘徊。"),
        new CreatureReferenceProfile(CreatureReferenceKind.Antler, ScenicMonsterArchetype.Antler, "角冠兽", "red deer standing filetype:bitmap", "演化：一只参考鹿类照片塑形的角冠兽被写进了林地。"),
        new CreatureReferenceProfile(CreatureReferenceKind.Brute, ScenicMonsterArchetype.Brute, "岩壳怪", "mountain gorilla standing filetype:bitmap", "演化：一只参考大型猿类照片塑形的岩壳怪在石地上成型了。"),
        new CreatureReferenceProfile(CreatureReferenceKind.Stalker, ScenicMonsterArchetype.Stalker, "影行者", "masked warrior standing filetype:bitmap", "演化：一只参考人形战士轮廓塑形的影行者被写进了道路边缘。"),
        new CreatureReferenceProfile(CreatureReferenceKind.Warden, ScenicMonsterArchetype.Warden, "守门巨兵", "guardian statue standing filetype:bitmap", "演化：一只参考守卫雕像轮廓塑形的守门巨兵开始在遗迹附近游走。"),
        new CreatureReferenceProfile(CreatureReferenceKind.Crawler, ScenicMonsterArchetype.Crawler, "岩脊爬兽", "monitor lizard standing filetype:bitmap", "演化：一只参考巨蜥轮廓塑形的岩脊爬兽伏低身形掠过了石坡。"),
        new CreatureReferenceProfile(CreatureReferenceKind.Flamewing, ScenicMonsterArchetype.Flamewing, "焰翼兽", "golden eagle gliding filetype:bitmap", "演化：一只参考猛禽滑翔姿态塑形的焰翼兽开始在高空盘旋，并会喷吐火焰。"),
        new CreatureReferenceProfile(CreatureReferenceKind.Frostwing, ScenicMonsterArchetype.Frostwing, "霜翼兽", "snowy owl gliding filetype:bitmap", "演化：一只参考雪鸮滑翔姿态塑形的霜翼兽掠过天际，并会喷吐冰风。")
    };

    private readonly List<VoxelMonsterAgent> monsters = new();
    private Texture2D creatureReferencePreviewTexture;
    private bool creatureReferenceFetchInProgress;
    private float creatureReferenceRefreshTimer = CreatureReferenceRefreshInterval;
    private string creatureReferenceSyncState = "未载入";
    private string activeCreatureReferenceLabel = "尚无怪物参考";
    private string activeCreatureReferenceTitle = "怪物会参考真实动物和人形参考图来生成体态和比例。";
    private string activeCreatureReferenceQuery = string.Empty;
    private string activeCreatureReferenceUrl = string.Empty;
    private CreatureReferenceKind activeCreatureReferenceKind;
    private float creatureLineageTimer;

    private void BeginCreatureReferenceRefresh(bool force)
    {
        if (!OnlineReferencesEnabled)
        {
            creatureReferenceSyncState = "本地模式";
            activeCreatureReferenceTitle = "当前使用本地规则生成，在线参考已关闭。";
            return;
        }
        if (!Application.isPlaying || !isActiveAndEnabled || creatureReferenceFetchInProgress || IsBackroomsWorld)
        {
            return;
        }

        if (!force && creatureReferenceRefreshTimer < CreatureReferenceRefreshInterval)
        {
            return;
        }

        StartCoroutine(FetchCreatureReferenceCoroutine());
    }

    private void TickCreatureReferences()
    {
        if (!Application.isPlaying || !hasLoadedWorld || IsBackroomsWorld)
        {
            return;
        }

        creatureReferenceRefreshTimer += Time.deltaTime;
        if (creatureReferenceRefreshTimer >= CreatureReferenceRefreshInterval)
        {
            BeginCreatureReferenceRefresh(false);
        }

        CleanupMonsterList();
        TickCreatureLineages();
    }

    private IEnumerator FetchCreatureReferenceCoroutine()
    {
        creatureReferenceFetchInProgress = true;
        creatureReferenceSyncState = "查询中";

        int startIndex = random.Next(CreatureReferenceProfiles.Length);
        bool loaded = false;

        for (int offset = 0; offset < CreatureReferenceProfiles.Length; offset++)
        {
            CreatureReferenceProfile profile = CreatureReferenceProfiles[(startIndex + offset) % CreatureReferenceProfiles.Length];
            string searchQuery = BuildKeywordAwareSearchQuery(profile.Query);
            string requestUrl = CommonsSearchApiPrefix + Uri.EscapeDataString(searchQuery);

            UnityWebRequest request = UnityWebRequest.Get(requestUrl);
            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success)
            {
                request.Dispose();
                continue;
            }

            CommonsQueryResponse response = JsonUtility.FromJson<CommonsQueryResponse>(request.downloadHandler.text);
            request.Dispose();

            CommonsPage page = TrySelectCommonsPage(response);
            CommonsImageInfo imageInfo = page?.imageinfo != null && page.imageinfo.Length > 0 ? page.imageinfo[0] : null;
            if (imageInfo == null || string.IsNullOrWhiteSpace(imageInfo.thumburl))
            {
                continue;
            }

            UnityWebRequest textureRequest = UnityWebRequestTexture.GetTexture(imageInfo.thumburl, true);
            yield return textureRequest.SendWebRequest();
            if (textureRequest.result != UnityWebRequest.Result.Success)
            {
                textureRequest.Dispose();
                continue;
            }

            Texture2D texture = DownloadHandlerTexture.GetContent(textureRequest);
            textureRequest.Dispose();
            if (texture == null)
            {
                continue;
            }

            ReplaceCreatureReferencePreview(texture);
            activeCreatureReferenceKind = profile.Kind;
            activeCreatureReferenceLabel = profile.Label;
            activeCreatureReferenceTitle = CleanReferenceTitle(page.title);
            activeCreatureReferenceQuery = searchQuery;
            activeCreatureReferenceUrl = !string.IsNullOrWhiteSpace(imageInfo.descriptionurl) ? imageInfo.descriptionurl : imageInfo.url;
            creatureReferenceSyncState = "已同步";
            creatureReferenceRefreshTimer = 0f;
            SetStatus($"怪物参考图已更新：{activeCreatureReferenceLabel}。新的怪物会按这个轮廓继续生成。", 4.8f);
            loaded = true;

            if (monsters.Count < GetDesiredMonsterCount() && (monsters.Count == 0 || random.NextDouble() > 0.58))
            {
                TrySpawnMonsterFromProfile(profile, out _);
            }

            break;
        }

        if (!loaded)
        {
            creatureReferenceSyncState = "暂未取得新图";
            creatureReferenceRefreshTimer = CreatureReferenceRefreshInterval - CreatureReferenceRetryDelay;
        }

        creatureReferenceFetchInProgress = false;
    }

    private void EnsureMonsterPopulation(bool fillToTarget)
    {
        if (IsBackroomsWorld) return;
        CleanupMonsterList();
        int desiredCount = GetDesiredMonsterCount();
        int missing = desiredCount - monsters.Count;
        if (missing <= 0)
        {
            return;
        }

        int spawnCount = fillToTarget ? missing : Mathf.Min(1, missing);
        for (int i = 0; i < spawnCount; i++)
        {
            if (!TrySpawnMonster(out _))
            {
                break;
            }
        }
    }

    private bool TrySpawnMonster(out string message)
    {
        if (IsBackroomsWorld) { message = "后室保持封闭生态。"; return false; }
        CleanupMonsterList();
        if (monsters.Count >= GetDesiredMonsterCount())
        {
            message = "演化：怪物群落已经足够活跃了。";
            return false;
        }

        RebuildDirtyChunks();

        CreatureReferenceProfile profile = GetPreferredCreatureProfile();
        if (TrySpawnMonsterFromProfile(profile, out string spawnMessage))
        {
            message = spawnMessage;
            return true;
        }

        message = "演化：怪物巢群正在寻找下一块适合游走的地面。";
        return false;
    }

    private bool TrySpawnMonsterFromProfile(CreatureReferenceProfile profile, out string message)
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            Vector2Int column = currentWorldRadius > WorldRadius + 4 && random.NextDouble() > 0.5
                ? RandomExpansionFlatColumn(Mathf.Max(6, currentWorldRadius - 10), currentWorldRadius, 2, 3, true, RemoteEvolutionMinRadius)
                : RandomFlatColumn(true, RemoteEvolutionMinRadius, 2, 3);

            if (TryCreateMonsterAt(column, profile, out _))
            {
                message = profile.SpawnMessage;
                return true;
            }
        }

        message = "演化：怪物巢群正在寻找下一块适合游走的地面。";
        return false;
    }

    private bool TryCreateMonsterAt(Vector2Int column, CreatureReferenceProfile profile, out VoxelMonsterAgent monster)
    {
        monster = null;
        if (IsBackroomsWorld || !IsWalkableColumn(column) || !surfaceHeights.TryGetValue(column, out int surfaceY) || IsColumnInPlayerQuietZone(column, 3f))
        {
            return false;
        }

        Vector3 spawnPosition = GridToWorldPosition(column.x, surfaceY + 1.2f, column.y);
        if (playerRoot != null && Vector3.Distance(playerRoot.position, spawnPosition) < 3.2f)
        {
            return false;
        }

        GameObject root = new GameObject(profile.Label);
        root.transform.SetParent(worldRoot, false);
        root.transform.position = spawnPosition;

        monster = root.AddComponent<VoxelMonsterAgent>();
        CreatureGenome genome = CreateAdaptiveCreatureGenome(profile.Archetype, out int lineageSeed);
        monster.Initialize(this, profile.Archetype, spawnPosition, lineageSeed, genome);
        monsters.Add(monster);
        return true;
    }

    private void TickCreatureLineages()
    {
        // Replace at most one distant, unseen individual per minute. The population cap is unchanged.
        // A replacement is created successfully before its predecessor is retired.
        if (AdaptiveEvolutionPaused || playerRoot == null) return;
        creatureLineageTimer += Time.deltaTime;
        if (creatureLineageTimer < 60f) return;
        creatureLineageTimer = 0f;
        if (monsters.Count < GetDesiredMonsterCount()) { EnsureMonsterPopulation(false); return; }
        VoxelMonsterAgent retiring = null;
        float farthest = 4.5f;
        foreach (VoxelMonsterAgent creature in monsters)
        {
            if (creature == null) continue;
            Vector3 offset = creature.transform.position - playerRoot.position;
            float distance = offset.magnitude;
            if (distance < farthest) continue;
            if (playerCamera != null && Vector3.Dot(playerCamera.transform.forward, offset.normalized) > -0.1f) continue;
            retiring = creature;
            farthest = distance;
        }
        if (retiring == null) return;
        int countBefore = monsters.Count;
        if (!TrySpawnMonsterFromProfile(GetLeastRepresentedCreatureProfile(), out _) || monsters.Count <= countBefore) return;
        monsters.Remove(retiring);
        retiring.gameObject.SetActive(false);
        Destroy(retiring.gameObject);
    }

    private CreatureReferenceProfile GetLeastRepresentedCreatureProfile()
    {
        int start = random.Next(CreatureReferenceProfiles.Length);
        CreatureReferenceProfile selected = CreatureReferenceProfiles[start];
        int minimum = int.MaxValue;
        for (int i = 0; i < CreatureReferenceProfiles.Length; i++)
        {
            CreatureReferenceProfile profile = CreatureReferenceProfiles[(start + i) % CreatureReferenceProfiles.Length];
            if (IsFlyingArchetype(profile.Archetype) && !SupportsFlyingCreatures()) continue;
            int count = 0;
            foreach (VoxelMonsterAgent creature in monsters)
                if (creature != null && creature.Archetype == profile.Archetype) count++;
            if (count < minimum) { minimum = count; selected = profile; }
        }
        return selected;
    }

    private void ResetCreatureRuntimeState()
    {
        for (int i = monsters.Count - 1; i >= 0; i--)
        {
            if (monsters[i] != null)
            {
                monsters[i].gameObject.SetActive(false);
                Destroy(monsters[i].gameObject);
            }
        }

        monsters.Clear();
        creatureLineageTimer = 0f;
    }

    private void DrawCreatureReferencePanel()
    {
        Rect panelRect = new Rect(Screen.width - 284f, 356f, 268f, 292f);
        Rect previewRect = new Rect(panelRect.x + 12f, panelRect.y + 76f, panelRect.width - 24f, 124f);
        GUIStyle wrapStyle = compactWrapStyle ?? bodyStyle;

        GUI.color = new Color(0f, 0f, 0f, 0.45f);
        GUI.Box(panelRect, GUIContent.none);
        GUI.color = Color.white;

        int humanoidCount = CountMonstersByBodyClass(true);
        int quadrupedCount = CountMonstersByBodyClass(false);
        int flyingCount = CountFlyingMonsters();
        GUI.Label(new Rect(panelRect.x + 12f, panelRect.y + 10f, panelRect.width - 24f, 22f), "怪物参考图", titleStyle);
        GUI.Label(new Rect(panelRect.x + 12f, panelRect.y + 34f, 210f, 20f), $"状态 {creatureReferenceSyncState}   数量 {monsters.Count}", wrapStyle);
        GUI.Label(new Rect(panelRect.x + 12f, panelRect.y + 52f, 210f, 18f), $"人形 {humanoidCount}   四足 {quadrupedCount}   飞行 {flyingCount}", wrapStyle);

        Rect refreshButtonRect = new Rect(panelRect.x + panelRect.width - 96f, panelRect.y + 28f, 84f, 24f);
        GUI.enabled = !creatureReferenceFetchInProgress;
        if (GUI.Button(refreshButtonRect, creatureReferenceFetchInProgress ? "同步中" : "刷新"))
        {
            BeginCreatureReferenceRefresh(true);
        }

        GUI.enabled = true;

        if (creatureReferencePreviewTexture != null)
        {
            GUI.DrawTexture(previewRect, creatureReferencePreviewTexture, ScaleMode.ScaleAndCrop, true);
        }
        else
        {
            GUI.Box(previewRect, "等待怪物参考图");
        }

        GUI.Label(new Rect(panelRect.x + 12f, panelRect.y + 206f, panelRect.width - 24f, 18f), $"主题 {activeCreatureReferenceLabel}", wrapStyle);
        GUI.Label(new Rect(panelRect.x + 12f, panelRect.y + 224f, panelRect.width - 24f, 30f), activeCreatureReferenceTitle, wrapStyle);

        string displayQuery = string.IsNullOrWhiteSpace(activeCreatureReferenceQuery)
            ? "等待自动选择关键词"
            : activeCreatureReferenceQuery.Replace(" filetype:bitmap", string.Empty);
        string sourceState = string.IsNullOrWhiteSpace(activeCreatureReferenceUrl) ? "等待新图" : "Wikimedia Commons";
        GUI.Label(new Rect(panelRect.x + 12f, panelRect.y + 252f, panelRect.width - 24f, 18f), $"关键词 {displayQuery}", wrapStyle);
        GUI.Label(new Rect(panelRect.x + 12f, panelRect.y + 270f, panelRect.width - 24f, 18f), $"来源 {sourceState}", wrapStyle);
    }

    private void ReleaseCreatureResources()
    {
        if (creatureReferencePreviewTexture != null)
        {
            Destroy(creatureReferencePreviewTexture);
            creatureReferencePreviewTexture = null;
        }
    }

    private void ReplaceCreatureReferencePreview(Texture2D texture)
    {
        if (creatureReferencePreviewTexture != null && creatureReferencePreviewTexture != texture)
        {
            Destroy(creatureReferencePreviewTexture);
        }

        creatureReferencePreviewTexture = texture;
        creatureReferencePreviewTexture.name = "CreatureReferencePreviewTexture";
        creatureReferencePreviewTexture.wrapMode = TextureWrapMode.Clamp;
        creatureReferencePreviewTexture.filterMode = FilterMode.Bilinear;
    }

    private void CleanupMonsterList()
    {
        for (int i = monsters.Count - 1; i >= 0; i--)
        {
            if (monsters[i] == null)
            {
                monsters.RemoveAt(i);
            }
        }
    }

    private CreatureReferenceProfile GetPreferredCreatureProfile()
    {
        if (random.NextDouble() < 0.25 + AdaptiveCreatureVariation * 0.45)
            return GetLeastRepresentedCreatureProfile();
        int humanoidCount = CountMonstersByBodyClass(true);
        int quadrupedCount = CountMonstersByBodyClass(false);
        int flyingCount = CountFlyingMonsters();
        if (SupportsFlyingCreatures() && flyingCount == 0 && random.NextDouble() > 0.28)
        {
            return GetFlyingBiasedProfile();
        }

        int desiredFlying = SupportsFlyingCreatures()
            ? Mathf.Clamp(1 + Mathf.RoundToInt((MountainBias + WaterBias + CreatureDensityBias) * 0.8f), 1, 2)
            : 0;
        if (desiredFlying > 0 && flyingCount < desiredFlying && random.NextDouble() > 0.52)
        {
            return GetFlyingBiasedProfile();
        }

        if (humanoidCount == 0 && monsters.Count > 0)
        {
            return GetBodyClassBiasedProfile(true);
        }

        if (quadrupedCount == 0 && monsters.Count > 0)
        {
            return GetBodyClassBiasedProfile(false);
        }

        if (humanoidCount + 1 < quadrupedCount && random.NextDouble() > 0.35)
        {
            return GetBodyClassBiasedProfile(true);
        }

        if (quadrupedCount + 1 < humanoidCount && random.NextDouble() > 0.35)
        {
            return GetBodyClassBiasedProfile(false);
        }

        if (activeCreatureReferenceKind != CreatureReferenceKind.None)
        {
            for (int i = 0; i < CreatureReferenceProfiles.Length; i++)
            {
                if (CreatureReferenceProfiles[i].Kind == activeCreatureReferenceKind)
                {
                    return CreatureReferenceProfiles[i];
                }
            }
        }

        if (TryResolveCreatureConceptFromCorpus(out CreatureReferenceKind conceptKind))
        {
            return FindProfile(conceptKind);
        }

        if (OpenAssetSuggestsAerialCreature())
        {
            return GetFlyingBiasedProfile();
        }

        if (OpenAssetSuggestsCrawlerCreature())
        {
            return FindProfile(CreatureReferenceKind.Crawler);
        }

        if (OpenAssetSuggestsAntlerCreature())
        {
            return FindProfile(CreatureReferenceKind.Antler);
        }

        if (OpenAssetSuggestsLupineCreature())
        {
            return FindProfile(CreatureReferenceKind.Lupine);
        }

        if (OpenAssetSuggestsTuskCreature())
        {
            return FindProfile(CreatureReferenceKind.Tusk);
        }

        if (SandBias > 0.7f)
        {
            return FindProfile(CreatureReferenceKind.Tusk);
        }

        if (IsFrozenWorld && random.NextDouble() > 0.3)
        {
            return FindProfile(CreatureReferenceKind.Frostwing);
        }

        if (IsVolcanicWorld && random.NextDouble() > 0.34)
        {
            return FindProfile(CreatureReferenceKind.Flamewing);
        }

        if (MountainBias > 0.72f && ForestBias < 0.55f)
        {
            return random.NextDouble() > 0.4
                ? GetFlyingBiasedProfile()
                : (random.NextDouble() > 0.48
                    ? FindProfile(CreatureReferenceKind.Brute)
                    : FindProfile(CreatureReferenceKind.Crawler));
        }

        if (ForestBias + MeadowBias > 1.02f)
        {
            return random.NextDouble() > 0.58f ? GetFlyingBiasedProfile() : (random.NextDouble() > 0.42f ? FindProfile(CreatureReferenceKind.Antler) : FindProfile(CreatureReferenceKind.Lupine));
        }

        if (RuinBias > 0.62f)
        {
            return random.NextDouble() > 0.48 ? FindProfile(CreatureReferenceKind.Warden) : FindProfile(CreatureReferenceKind.Stalker);
        }

        if (WaterBias > 0.62f && PathBias > 0.55f)
        {
            return random.NextDouble() > 0.52 ? FindProfile(CreatureReferenceKind.Stalker) : FindProfile(CreatureReferenceKind.Lupine);
        }

        return CreatureReferenceProfiles[random.Next(CreatureReferenceProfiles.Length)];
    }

    private CreatureReferenceProfile GetBodyClassBiasedProfile(bool humanoid)
    {
        if (humanoid)
        {
            if (RuinBias > 0.62f)
            {
                return random.NextDouble() > 0.4 ? FindProfile(CreatureReferenceKind.Warden) : FindProfile(CreatureReferenceKind.Stalker);
            }

            if (MountainBias > 0.68f)
            {
                return random.NextDouble() > 0.45 ? FindProfile(CreatureReferenceKind.Brute) : FindProfile(CreatureReferenceKind.Warden);
            }

            return random.NextDouble() > 0.48 ? FindProfile(CreatureReferenceKind.Stalker) : FindProfile(CreatureReferenceKind.Brute);
        }

        if (SandBias > 0.7f)
        {
            return FindProfile(CreatureReferenceKind.Tusk);
        }

        if (MountainBias > 0.7f || WaterBias > 0.64f)
        {
            return random.NextDouble() > 0.46 ? FindProfile(CreatureReferenceKind.Crawler) : FindProfile(CreatureReferenceKind.Lupine);
        }

        if (ForestBias + MeadowBias > 1.02f)
        {
            return random.NextDouble() > 0.38 ? FindProfile(CreatureReferenceKind.Antler) : FindProfile(CreatureReferenceKind.Lupine);
        }

        return random.NextDouble() > 0.5 ? FindProfile(CreatureReferenceKind.Crawler) : FindProfile(CreatureReferenceKind.Tusk);
    }

    private CreatureReferenceProfile GetFlyingBiasedProfile()
    {
        if (IsFrozenWorld || WaterBias > 0.66f)
        {
            return FindProfile(CreatureReferenceKind.Frostwing);
        }

        if (IsVolcanicWorld || IsAridWorld || MountainBias > 0.62f)
        {
            return FindProfile(CreatureReferenceKind.Flamewing);
        }

        return random.NextDouble() > 0.5 ? FindProfile(CreatureReferenceKind.Frostwing) : FindProfile(CreatureReferenceKind.Flamewing);
    }

    private CreatureReferenceProfile FindProfile(CreatureReferenceKind kind)
    {
        for (int i = 0; i < CreatureReferenceProfiles.Length; i++)
        {
            if (CreatureReferenceProfiles[i].Kind == kind)
            {
                return CreatureReferenceProfiles[i];
            }
        }

        return CreatureReferenceProfiles[0];
    }

    private int CountMonstersByBodyClass(bool humanoid)
    {
        int count = 0;
        for (int i = 0; i < monsters.Count; i++)
        {
            VoxelMonsterAgent monster = monsters[i];
            if (monster == null)
            {
                continue;
            }

            if (IsFlyingArchetype(monster.Archetype))
            {
                continue;
            }

            if (IsHumanoidArchetype(monster.Archetype) == humanoid)
            {
                count++;
            }
        }

        return count;
    }

    private static bool IsHumanoidArchetype(ScenicMonsterArchetype archetype)
    {
        return archetype == ScenicMonsterArchetype.Brute ||
               archetype == ScenicMonsterArchetype.Stalker ||
               archetype == ScenicMonsterArchetype.Warden;
    }

    private static bool IsFlyingArchetype(ScenicMonsterArchetype archetype)
    {
        return archetype == ScenicMonsterArchetype.Flamewing ||
               archetype == ScenicMonsterArchetype.Frostwing;
    }

    private bool SupportsFlyingCreatures()
    {
        return IsVolcanicWorld ||
               IsFrozenWorld ||
               IsCoastalWorld ||
               MountainBias > 0.56f ||
               currentWorldRadius > WorldRadius + 6;
    }

    private int CountFlyingMonsters()
    {
        int count = 0;
        for (int i = 0; i < monsters.Count; i++)
        {
            if (monsters[i] != null && IsFlyingArchetype(monsters[i].Archetype))
            {
                count++;
            }
        }

        return count;
    }

    private int GetDesiredMonsterCount()
    {
        float densityPressure = SceneryDensityPressure;
        float pressureScale = Mathf.Lerp(1f, 0.68f, densityPressure);
        int desired = Mathf.RoundToInt((1 + currentWorldRadius / 24 + evolutionStage / 13 + Mathf.RoundToInt(CreatureDensityBias * 2f)) * pressureScale);
        int maxCount = densityPressure > 0.72f ? 5 : 6;
        return Mathf.Clamp(desired, 2, maxCount);
    }
}
