using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

public sealed partial class EvolvingVoxelGame
{
    [Serializable]
    private sealed class CommonsQueryResponse
    {
        public CommonsQuery query;
    }

    [Serializable]
    private sealed class CommonsQuery
    {
        public CommonsPage[] pages;
    }

    [Serializable]
    private sealed class CommonsPage
    {
        public string title;
        public CommonsImageInfo[] imageinfo;
    }

    [Serializable]
    private sealed class CommonsImageInfo
    {
        public string thumburl;
        public string descriptionurl;
        public string url;
    }

    private enum ReferenceThemeKind
    {
        None,
        ForestTrail,
        WaterfallCliff,
        StoneStatue,
        TempleRuin,
        MountainRoad,
        DesertDunes,
        ObeliskRuin,
        WadiTrail,
        CoastalCliff,
        LighthouseHarbor,
        WetlandChannels,
        DeltaBoardwalk,
        VolcanicRidge,
        BasaltSanctuary,
        AlpineRidge
    }

    private readonly struct ReferenceThemeProfile
    {
        public readonly ReferenceThemeKind Kind;
        public readonly string Label;
        public readonly string Query;

        public ReferenceThemeProfile(ReferenceThemeKind kind, string label, string query)
        {
            Kind = kind;
            Label = label;
            Query = query;
        }
    }

    private const float ReferenceRefreshInterval = 34f;
    private const float ReferenceRetryDelay = 10f;
    private const float ReferenceEvolutionChance = 0.34f;
    private const float ReferenceThemeInfluenceChance = 0.68f;
    private const string CommonsSearchApiPrefix = "https://commons.wikimedia.org/w/api.php?action=query&generator=search&gsrnamespace=6&gsrlimit=6&prop=imageinfo&iiprop=url&iiurlwidth=320&format=json&formatversion=2&origin=*&gsrsearch=";

    private static readonly ReferenceThemeProfile[] VerdantReferenceThemeProfiles =
    {
        new ReferenceThemeProfile(ReferenceThemeKind.ForestTrail, "森林步道", "forest path filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.WaterfallCliff, "瀑布峭壁", "waterfall cliff filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.StoneStatue, "石雕地标", "stone statue park filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.TempleRuin, "遗迹圣所", "stone temple ruin filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.MountainRoad, "山地道路", "mountain road trail filetype:bitmap")
    };

    private static readonly ReferenceThemeProfile[] AridReferenceThemeProfiles =
    {
        new ReferenceThemeProfile(ReferenceThemeKind.DesertDunes, "风蚀沙丘", "desert dunes sandstone cliff filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.ObeliskRuin, "方尖碑遗迹", "obelisk desert monument filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.TempleRuin, "沙海圣所", "desert temple ruin sandstone filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.WadiTrail, "干河谷道路", "wadi desert trail canyon filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.StoneStatue, "风蚀石像", "desert stone statue monument filetype:bitmap")
    };

    private static readonly ReferenceThemeProfile[] CoastalReferenceThemeProfiles =
    {
        new ReferenceThemeProfile(ReferenceThemeKind.CoastalCliff, "海岸崖壁", "coastal cliff shoreline filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.LighthouseHarbor, "灯塔港湾", "lighthouse harbor pier architecture filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.MountainRoad, "海崖道路", "coastal road sea cliff filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.StoneStatue, "海角石碑", "coastal stone monument headland filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.TempleRuin, "海岸遗迹", "coastal ruin temple cliff filetype:bitmap")
    };

    private static readonly ReferenceThemeProfile[] WetlandReferenceThemeProfiles =
    {
        new ReferenceThemeProfile(ReferenceThemeKind.WetlandChannels, "湿地水网", "wetland marsh channels filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.DeltaBoardwalk, "三角洲栈道", "river delta boardwalk reed filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.ForestTrail, "水岸林径", "wetland forest path filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.TempleRuin, "水泽圣所", "wetland ruin shrine filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.StoneStatue, "湿地石像", "marsh stone statue filetype:bitmap")
    };

    private static readonly ReferenceThemeProfile[] VolcanicReferenceThemeProfiles =
    {
        new ReferenceThemeProfile(ReferenceThemeKind.VolcanicRidge, "火山脊线", "volcanic ridge basalt landscape filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.BasaltSanctuary, "玄武圣所", "volcanic basalt shrine ruin filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.MountainRoad, "火山山道", "volcanic mountain trail filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.StoneStatue, "熔蚀石像", "volcanic stone statue basalt filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.TempleRuin, "火山遗迹", "volcanic ruin temple filetype:bitmap")
    };

    private static readonly ReferenceThemeProfile[] FrozenReferenceThemeProfiles =
    {
        new ReferenceThemeProfile(ReferenceThemeKind.AlpineRidge, "寒地山脊", "snow ridge alpine landscape filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.MountainRoad, "雪岭山道", "snow mountain road filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.TempleRuin, "寒地遗迹", "snow ruin shrine filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.StoneStatue, "冰原石像", "frozen stone statue filetype:bitmap"),
        new ReferenceThemeProfile(ReferenceThemeKind.ForestTrail, "寒林步道", "snow forest path filetype:bitmap")
    };

    private Texture2D referencePreviewTexture;
    private bool referenceFetchInProgress;
    private float referenceRefreshTimer = ReferenceRefreshInterval;
    private string referenceSyncState = "未载入";
    private string activeReferenceThemeLabel = "尚无参考图";
    private string activeReferenceTitle = "程序会联网抓取与当前世界概念一致的真实场景图片，并用它持续纠偏场景生成。";
    private string activeReferenceQuery = string.Empty;
    private string activeReferenceUrl = string.Empty;
    private ReferenceThemeKind activeReferenceTheme;

    private void BeginReferencePhotoRefresh(bool force)
    {
        if (!OnlineReferencesEnabled)
        {
            referenceSyncState = "本地模式";
            activeReferenceTitle = "当前使用本地规则生成，在线参考已关闭。";
            return;
        }
        if (!Application.isPlaying || !isActiveAndEnabled || referenceFetchInProgress || IsAlbumDreamWorld)
        {
            return;
        }

        if (!force && referenceRefreshTimer < ReferenceRefreshInterval)
        {
            return;
        }

        StartCoroutine(FetchReferencePhotoCoroutine());
    }

    private void TickReferencePhotos()
    {
        if (!Application.isPlaying || !hasLoadedWorld)
        {
            return;
        }

        referenceRefreshTimer += Time.deltaTime;
        if (referenceRefreshTimer >= ReferenceRefreshInterval)
        {
            BeginReferencePhotoRefresh(false);
        }
    }

    private IEnumerator FetchReferencePhotoCoroutine()
    {
        referenceFetchInProgress = true;
        referenceSyncState = "查询中";

        ReferenceThemeProfile[] referenceProfiles = GetReferenceThemeProfilesForCurrentWorld();
        int startIndex = random.Next(referenceProfiles.Length);
        bool loaded = false;

        for (int offset = 0; offset < referenceProfiles.Length; offset++)
        {
            ReferenceThemeProfile profile = referenceProfiles[(startIndex + offset) % referenceProfiles.Length];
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

            ReplaceReferencePreviewTexture(texture);
            activeReferenceTheme = profile.Kind;
            activeReferenceThemeLabel = profile.Label;
            activeReferenceTitle = CleanReferenceTitle(page.title);
            activeReferenceQuery = searchQuery;
            activeReferenceUrl = !string.IsNullOrWhiteSpace(imageInfo.descriptionurl) ? imageInfo.descriptionurl : imageInfo.url;
            referenceSyncState = "已同步";
            referenceRefreshTimer = 0f;
            SetStatus($"联网参考图已更新：{activeReferenceThemeLabel}。场景会据此继续细化。", 4.8f);
            loaded = true;
            break;
        }

        if (!loaded)
        {
            referenceSyncState = "暂未取得新图";
            referenceRefreshTimer = ReferenceRefreshInterval - ReferenceRetryDelay;
        }

        referenceFetchInProgress = false;
    }

    private ReferenceThemeProfile[] GetReferenceThemeProfilesForCurrentWorld()
    {
        if (IsAridWorld)
        {
            return AridReferenceThemeProfiles;
        }

        if (IsVolcanicWorld)
        {
            return VolcanicReferenceThemeProfiles;
        }

        if (IsWetlandWorld)
        {
            return WetlandReferenceThemeProfiles;
        }

        if (IsCoastalWorld)
        {
            return CoastalReferenceThemeProfiles;
        }

        if (IsFrozenWorld)
        {
            return FrozenReferenceThemeProfiles;
        }

        return VerdantReferenceThemeProfiles;
    }

    private CommonsPage TrySelectCommonsPage(CommonsQueryResponse response)
    {
        if (response?.query?.pages == null)
        {
            return null;
        }

        for (int i = 0; i < response.query.pages.Length; i++)
        {
            CommonsPage page = response.query.pages[i];
            if (page?.imageinfo == null || page.imageinfo.Length == 0)
            {
                continue;
            }

            CommonsImageInfo info = page.imageinfo[0];
            if (!string.IsNullOrWhiteSpace(info.thumburl))
            {
                return page;
            }
        }

        return null;
    }

    private void ReplaceReferencePreviewTexture(Texture2D texture)
    {
        if (referencePreviewTexture != null && referencePreviewTexture != texture)
        {
            Destroy(referencePreviewTexture);
        }

        referencePreviewTexture = texture;
        referencePreviewTexture.name = "ReferencePreviewTexture";
        referencePreviewTexture.wrapMode = TextureWrapMode.Clamp;
        referencePreviewTexture.filterMode = FilterMode.Bilinear;
    }

    private void DrawReferencePhotoPanel()
    {
        Rect panelRect = new Rect(Screen.width - 284f, 56f, 268f, 292f);
        Rect previewRect = new Rect(panelRect.x + 12f, panelRect.y + 64f, panelRect.width - 24f, 136f);
        GUIStyle wrapStyle = compactWrapStyle ?? bodyStyle;

        GUI.color = new Color(0f, 0f, 0f, 0.45f);
        GUI.Box(panelRect, GUIContent.none);
        GUI.color = Color.white;

        GUI.Label(new Rect(panelRect.x + 12f, panelRect.y + 10f, panelRect.width - 24f, 22f), "真实场景参考图", titleStyle);
        GUI.Label(new Rect(panelRect.x + 12f, panelRect.y + 34f, 150f, 20f), $"状态 {referenceSyncState}", wrapStyle);

        Rect refreshButtonRect = new Rect(panelRect.x + panelRect.width - 96f, panelRect.y + 28f, 84f, 24f);
        GUI.enabled = !referenceFetchInProgress;
        if (GUI.Button(refreshButtonRect, referenceFetchInProgress ? "同步中" : "刷新"))
        {
            BeginReferencePhotoRefresh(true);
        }

        GUI.enabled = true;

        if (referencePreviewTexture != null)
        {
            GUI.DrawTexture(previewRect, referencePreviewTexture, ScaleMode.ScaleAndCrop, true);
        }
        else
        {
            GUI.Box(previewRect, "等待联网参考图");
        }

        GUI.Label(new Rect(panelRect.x + 12f, panelRect.y + 206f, panelRect.width - 24f, 18f), $"主题 {activeReferenceThemeLabel}", wrapStyle);
        GUI.Label(new Rect(panelRect.x + 12f, panelRect.y + 224f, panelRect.width - 24f, 30f), activeReferenceTitle, wrapStyle);

        string displayQuery = string.IsNullOrWhiteSpace(activeReferenceQuery)
            ? "等待自动选择关键词"
            : activeReferenceQuery.Replace(" filetype:bitmap", string.Empty);
        string sourceState = string.IsNullOrWhiteSpace(activeReferenceUrl) ? "等待新图" : "Wikimedia Commons";
        GUI.Label(new Rect(panelRect.x + 12f, panelRect.y + 252f, panelRect.width - 24f, 18f), $"关键词 {displayQuery}", wrapStyle);
        GUI.Label(new Rect(panelRect.x + 12f, panelRect.y + 270f, panelRect.width - 24f, 18f), $"来源 {sourceState}", wrapStyle);
    }

    private bool TryApplyReferenceGuidedEvolution(out string message)
    {
        message = "演化：系统正在等待新的现实参考图。";
        if (activeReferenceTheme == ReferenceThemeKind.None || random.NextDouble() > ReferenceEvolutionChance)
        {
            return false;
        }

        bool success = false;
        string themedMessage = string.Empty;

        switch (activeReferenceTheme)
        {
            case ReferenceThemeKind.ForestTrail:
                success = random.NextDouble() < ReferenceThemeInfluenceChance
                    ? TryCreateRoad(out themedMessage)
                    : TryGrowGrove(out themedMessage);
                if (!success)
                {
                    success = TryCreateWaterGarden(out themedMessage) || TrySpreadMeadow(out themedMessage);
                }

                break;
            case ReferenceThemeKind.WaterfallCliff:
                success = random.NextDouble() < ReferenceThemeInfluenceChance
                    ? TryCreateWaterfall(out themedMessage)
                    : TryCreateBoulderField(out themedMessage);
                if (!success)
                {
                    success = TryCreateWaterGarden(out themedMessage) || TryRaiseTerrain(out themedMessage);
                }

                break;
            case ReferenceThemeKind.StoneStatue:
                success = random.NextDouble() < ReferenceThemeInfluenceChance
                    ? TryCreateStatue(out themedMessage)
                    : TryCreateStoneRing(out themedMessage);
                if (!success)
                {
                    success = TryCreateTerracedSanctuary(out themedMessage);
                }

                break;
            case ReferenceThemeKind.TempleRuin:
                success = random.NextDouble() < ReferenceThemeInfluenceChance
                    ? TryCreateTerracedSanctuary(out themedMessage)
                    : TryCreateStoneRing(out themedMessage);
                if (!success)
                {
                    success = TryCreateLivingBuilding(out themedMessage);
                }

                if (!success && buildings.Count > 0)
                {
                    success = TryRefineExistingBuilding(out themedMessage);
                }

                break;
            case ReferenceThemeKind.MountainRoad:
                success = random.NextDouble() < ReferenceThemeInfluenceChance
                    ? TryCreateRoad(out themedMessage)
                    : TryCreateBoulderField(out themedMessage);
                if (!success)
                {
                    success = TryRaiseTerrain(out themedMessage);
                }

                break;
            case ReferenceThemeKind.DesertDunes:
                success = random.NextDouble() < ReferenceThemeInfluenceChance
                    ? TryRaiseTerrain(out themedMessage)
                    : TryCreateBoulderField(out themedMessage);
                if (!success)
                {
                    success = TryEnhanceEnvironmentPrecision(out themedMessage) || TryCreateRoad(out themedMessage);
                }

                break;
            case ReferenceThemeKind.ObeliskRuin:
                success = random.NextDouble() < ReferenceThemeInfluenceChance
                    ? TryCreateObelisk(out themedMessage)
                    : TryCreateStoneRing(out themedMessage);
                if (!success)
                {
                    success = TryCreateTerracedSanctuary(out themedMessage) || TryCreateStatue(out themedMessage);
                }

                break;
            case ReferenceThemeKind.WadiTrail:
                success = random.NextDouble() < ReferenceThemeInfluenceChance
                    ? TryCreateRoad(out themedMessage)
                    : TryRaiseTerrain(out themedMessage);
                if (!success)
                {
                    success = TryEnhanceEnvironmentPrecision(out themedMessage) || (AllowsRareOasis && TryCreateWaterGarden(out themedMessage));
                }

                break;
            case ReferenceThemeKind.CoastalCliff:
                success = random.NextDouble() < ReferenceThemeInfluenceChance
                    ? TryCreateBoulderField(out themedMessage)
                    : TryRaiseTerrain(out themedMessage);
                if (!success)
                {
                    success = TryCreateWaterGarden(out themedMessage) || TryEnhanceEnvironmentPrecision(out themedMessage);
                }

                break;
            case ReferenceThemeKind.LighthouseHarbor:
                success = random.NextDouble() < ReferenceThemeInfluenceChance
                    ? TryCreateRoad(out themedMessage)
                    : TryCreateLivingBuilding(out themedMessage);
                if (!success)
                {
                    success = TryCreateStatue(out themedMessage) || TryEnhanceEnvironmentPrecision(out themedMessage);
                }

                break;
            case ReferenceThemeKind.WetlandChannels:
                success = random.NextDouble() < ReferenceThemeInfluenceChance
                    ? TryCreateWaterGarden(out themedMessage)
                    : TryEnhanceEnvironmentPrecision(out themedMessage);
                if (!success)
                {
                    success = TrySpreadMeadow(out themedMessage) || TryRaiseTerrain(out themedMessage);
                }

                break;
            case ReferenceThemeKind.DeltaBoardwalk:
                success = random.NextDouble() < ReferenceThemeInfluenceChance
                    ? TryCreateRoad(out themedMessage)
                    : TryCreateWaterGarden(out themedMessage);
                if (!success)
                {
                    success = TryGrowGrove(out themedMessage) || TryEnhanceEnvironmentPrecision(out themedMessage);
                }

                break;
            case ReferenceThemeKind.VolcanicRidge:
                success = random.NextDouble() < ReferenceThemeInfluenceChance
                    ? TryRaiseTerrain(out themedMessage)
                    : TryCreateBoulderField(out themedMessage);
                if (!success)
                {
                    success = TryBuildCrystalSpire(out themedMessage) || TryEnhanceEnvironmentPrecision(out themedMessage);
                }

                break;
            case ReferenceThemeKind.BasaltSanctuary:
                success = random.NextDouble() < ReferenceThemeInfluenceChance
                    ? TryCreateTerracedSanctuary(out themedMessage)
                    : TryCreateStatue(out themedMessage);
                if (!success)
                {
                    success = TryCreateLivingBuilding(out themedMessage) || TryEnhanceEnvironmentPrecision(out themedMessage);
                }

                break;
            case ReferenceThemeKind.AlpineRidge:
                success = random.NextDouble() < ReferenceThemeInfluenceChance
                    ? TryCreateBoulderField(out themedMessage)
                    : TryRaiseTerrain(out themedMessage);
                if (!success)
                {
                    success = TryCreateRoad(out themedMessage) || TryEnhanceEnvironmentPrecision(out themedMessage);
                }

                break;
        }

        if (!success)
        {
            return false;
        }

        message = $"{themedMessage} 参考主题：{activeReferenceThemeLabel}。";
        return true;
    }

    private void ReleaseReferencePhotoResources()
    {
        if (referencePreviewTexture != null)
        {
            Destroy(referencePreviewTexture);
            referencePreviewTexture = null;
        }
    }

    private static string CleanReferenceTitle(string rawTitle)
    {
        if (string.IsNullOrWhiteSpace(rawTitle))
        {
            return "来自 Wikimedia Commons 的真实场景参考图";
        }

        string title = rawTitle;
        if (title.StartsWith("File:", StringComparison.OrdinalIgnoreCase))
        {
            title = title.Substring(5);
        }

        title = title.Replace('_', ' ');
        int extensionIndex = title.LastIndexOf('.');
        if (extensionIndex > 0)
        {
            title = title.Substring(0, extensionIndex);
        }

        return title.Length > 42 ? $"{title.Substring(0, 39)}..." : title;
    }
}
