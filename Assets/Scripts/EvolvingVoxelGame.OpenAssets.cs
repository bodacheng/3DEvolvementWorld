using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

public sealed partial class EvolvingVoxelGame
{
    [Serializable]
    private sealed class PolyHavenModelAssetData
    {
        public string id;
        public string name;
        public int type;
        public int download_count;
        public string thumbnail_url;
        public string[] categories;
        public string[] tags;
    }

    private enum OpenAssetDomainKind
    {
        None,
        Flora,
        Mobility,
        Iconic,
        Creature
    }

    private sealed class OpenAssetReference
    {
        public OpenAssetDomainKind Domain;
        public string DomainLabel;
        public string Id;
        public string Name;
        public string ThumbnailUrl;
        public string[] Categories;
        public string[] Tags;
        public float Score;
        public int DownloadCount;
        public HashSet<string> NormalizedTokens;
    }

    private const float OpenAssetRefreshInterval = 61f;
    private const float OpenAssetRetryDelay = 16f;
    private const float OpenAssetCatalogLifetime = 480f;
    private const string PolyHavenModelAssetsUrl = "https://api.polyhaven.com/assets?type=models";

    private Texture2D openAssetPreviewTexture;
    private bool openAssetFetchInProgress;
    private float openAssetRefreshTimer = OpenAssetRefreshInterval;
    private float openAssetCatalogAge = OpenAssetCatalogLifetime;
    private bool forceOpenAssetCatalogRefresh;
    private string openAssetSyncState = "未载入";
    private string activeOpenAssetDomainLabel = "尚无开源3D参考";
    private string activeOpenAssetTitle = "程序会联网查找与当前世界语义接近的开源 3D 模型元数据，并把其结构词汇回灌给生成器。";
    private string activeOpenAssetId = string.Empty;
    private string activeOpenAssetSource = "Poly Haven";
    private OpenAssetReference activeOpenAssetReference;
    private readonly List<PolyHavenModelAssetData> cachedOpenAssetCatalog = new();

    private void BeginOpenAssetReferenceRefresh(bool force)
    {
        if (!OnlineReferencesEnabled)
        {
            openAssetSyncState = "本地模式";
            activeOpenAssetTitle = "当前使用本地规则生成，在线参考已关闭。";
            return;
        }
        if (!Application.isPlaying || !isActiveAndEnabled || openAssetFetchInProgress || IsAlbumDreamWorld)
        {
            return;
        }

        if (!force && openAssetRefreshTimer < OpenAssetRefreshInterval)
        {
            return;
        }

        forceOpenAssetCatalogRefresh |= force;
        StartCoroutine(FetchOpenAssetReferenceCoroutine());
    }

    private void TickOpenAssetReferences()
    {
        if (!Application.isPlaying || !hasLoadedWorld || sessionState != WorldSessionState.InWorld)
        {
            return;
        }

        openAssetRefreshTimer += Time.deltaTime;
        openAssetCatalogAge += Time.deltaTime;
        if (openAssetRefreshTimer >= OpenAssetRefreshInterval)
        {
            BeginOpenAssetReferenceRefresh(false);
        }
    }

    private IEnumerator FetchOpenAssetReferenceCoroutine()
    {
        openAssetFetchInProgress = true;
        openAssetSyncState = "查询中";
        bool needsCatalogFetch = forceOpenAssetCatalogRefresh || cachedOpenAssetCatalog.Count == 0 || openAssetCatalogAge >= OpenAssetCatalogLifetime;
        if (needsCatalogFetch)
        {
            UnityWebRequest request = UnityWebRequest.Get(PolyHavenModelAssetsUrl);
            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success)
            {
                request.Dispose();
                openAssetSyncState = "访问失败";
                openAssetRefreshTimer = OpenAssetRefreshInterval - OpenAssetRetryDelay;
                openAssetFetchInProgress = false;
                yield break;
            }

            string json = request.downloadHandler.text;
            request.Dispose();

            cachedOpenAssetCatalog.Clear();
            cachedOpenAssetCatalog.AddRange(ParsePolyHavenModelAssets(json));
            openAssetCatalogAge = 0f;
            forceOpenAssetCatalogRefresh = false;
        }

        OpenAssetDomainKind domain = SelectOpenAssetDomain();
        List<string> desiredTokens = BuildDesiredOpenAssetTokens(domain, out string domainLabel);
        OpenAssetReference reference = SelectBestOpenAssetReference(cachedOpenAssetCatalog, domain, domainLabel, desiredTokens);
        if (reference == null)
        {
            openAssetSyncState = "暂未匹配到";
            openAssetRefreshTimer = OpenAssetRefreshInterval - OpenAssetRetryDelay;
            openAssetFetchInProgress = false;
            yield break;
        }

        bool previewNeedsRefresh = activeOpenAssetReference == null
            || activeOpenAssetReference.Id != reference.Id
            || openAssetPreviewTexture == null;
        if (previewNeedsRefresh && !string.IsNullOrWhiteSpace(reference.ThumbnailUrl))
        {
            UnityWebRequest textureRequest = UnityWebRequestTexture.GetTexture(reference.ThumbnailUrl, true);
            yield return textureRequest.SendWebRequest();
            if (textureRequest.result == UnityWebRequest.Result.Success)
            {
                Texture2D texture = DownloadHandlerTexture.GetContent(textureRequest);
                if (texture != null)
                {
                    ReplaceOpenAssetPreviewTexture(texture);
                }
            }

            textureRequest.Dispose();
        }

        activeOpenAssetReference = reference;
        activeOpenAssetDomainLabel = reference.DomainLabel;
        activeOpenAssetTitle = $"{reference.Name}  下载量 {reference.DownloadCount}";
        activeOpenAssetId = reference.Id;
        activeOpenAssetSource = "Poly Haven / CC0 assets";
        openAssetSyncState = "已同步";
        openAssetRefreshTimer = 0f;
        SetStatus($"开源3D参考已更新：{reference.Name}。新的物件会参考它的结构词汇继续生成。", 5.2f);
        openAssetFetchInProgress = false;
    }

    private void DrawOpenAssetReferencePanel()
    {
        float panelY = Mathf.Max(356f, Mathf.Min(650f, Screen.height - 262f));
        Rect panelRect = new Rect(Screen.width - 284f, panelY, 268f, 246f);
        Rect previewRect = new Rect(panelRect.x + 12f, panelRect.y + 70f, panelRect.width - 24f, 104f);
        GUIStyle wrapStyle = compactWrapStyle ?? bodyStyle;

        GUI.color = new Color(0f, 0f, 0f, 0.45f);
        GUI.Box(panelRect, GUIContent.none);
        GUI.color = Color.white;

        GUI.Label(new Rect(panelRect.x + 12f, panelRect.y + 10f, panelRect.width - 24f, 22f), "开源3D参考", titleStyle);
        GUI.Label(new Rect(panelRect.x + 12f, panelRect.y + 34f, 170f, 18f), $"状态 {openAssetSyncState}", wrapStyle);
        GUI.Label(new Rect(panelRect.x + 12f, panelRect.y + 52f, 220f, 18f), $"域 {activeOpenAssetDomainLabel}", wrapStyle);

        Rect refreshButtonRect = new Rect(panelRect.x + panelRect.width - 96f, panelRect.y + 28f, 84f, 24f);
        GUI.enabled = !openAssetFetchInProgress;
        if (GUI.Button(refreshButtonRect, openAssetFetchInProgress ? "同步中" : "刷新"))
        {
            BeginOpenAssetReferenceRefresh(true);
        }

        GUI.enabled = true;

        if (openAssetPreviewTexture != null)
        {
            GUI.DrawTexture(previewRect, openAssetPreviewTexture, ScaleMode.ScaleAndCrop, true);
        }
        else
        {
            GUI.Box(previewRect, "等待开源3D模型参考");
        }

        GUI.Label(new Rect(panelRect.x + 12f, panelRect.y + 180f, panelRect.width - 24f, 18f), $"模型 {activeOpenAssetId}", wrapStyle);
        GUI.Label(new Rect(panelRect.x + 12f, panelRect.y + 198f, panelRect.width - 24f, 28f), activeOpenAssetTitle, wrapStyle);
        GUI.Label(new Rect(panelRect.x + 12f, panelRect.y + 226f, panelRect.width - 24f, 18f), $"来源 {activeOpenAssetSource}", wrapStyle);
    }

    private void ReleaseOpenAssetResources()
    {
        if (openAssetPreviewTexture != null)
        {
            Destroy(openAssetPreviewTexture);
            openAssetPreviewTexture = null;
        }
    }

    private void ResetOpenAssetRuntimeState()
    {
        openAssetRefreshTimer = OpenAssetRefreshInterval;
        openAssetCatalogAge = OpenAssetCatalogLifetime;
        forceOpenAssetCatalogRefresh = false;
        openAssetSyncState = "未载入";
        activeOpenAssetDomainLabel = "尚无开源3D参考";
        activeOpenAssetTitle = "程序会联网查找与当前世界语义接近的开源 3D 模型元数据，并把其结构词汇回灌给生成器。";
        activeOpenAssetId = string.Empty;
        activeOpenAssetSource = "Poly Haven";
        activeOpenAssetReference = null;
        cachedOpenAssetCatalog.Clear();
        if (openAssetPreviewTexture != null)
        {
            Destroy(openAssetPreviewTexture);
            openAssetPreviewTexture = null;
        }
    }

    private void ReplaceOpenAssetPreviewTexture(Texture2D texture)
    {
        if (openAssetPreviewTexture != null && openAssetPreviewTexture != texture)
        {
            Destroy(openAssetPreviewTexture);
        }

        openAssetPreviewTexture = texture;
        openAssetPreviewTexture.name = "OpenAssetPreviewTexture";
        openAssetPreviewTexture.wrapMode = TextureWrapMode.Clamp;
        openAssetPreviewTexture.filterMode = FilterMode.Bilinear;
    }

    private OpenAssetDomainKind SelectOpenAssetDomain()
    {
        float floraWeight = 0.2f + PropDensity * 0.45f + SucculentDensity * 0.75f + VegetationDensity * 0.24f;
        float mobilityWeight = SupportsRoadVehicles ? 0.18f + SettlementDensity * 0.62f + VehicleDensity * 0.95f + PathBias * 0.18f : 0.02f;
        float iconicWeight = 0.14f + Monumentality * 0.72f + ClassicalBias * 0.62f + RuinBias * 0.22f;
        float creatureWeight = 0.12f + CreatureDensityBias * 0.48f + (SupportsFlyingCreatures() ? 0.34f : 0f) + MountainBias * 0.18f + WaterBias * 0.18f;
        float total = floraWeight + mobilityWeight + iconicWeight + creatureWeight;
        float roll = (float)random.NextDouble() * Mathf.Max(0.01f, total);

        if ((roll -= floraWeight) <= 0f)
        {
            return OpenAssetDomainKind.Flora;
        }

        if ((roll -= mobilityWeight) <= 0f)
        {
            return OpenAssetDomainKind.Mobility;
        }

        if ((roll -= iconicWeight) <= 0f)
        {
            return OpenAssetDomainKind.Iconic;
        }

        return OpenAssetDomainKind.Creature;
    }

    private List<string> BuildDesiredOpenAssetTokens(OpenAssetDomainKind domain, out string domainLabel)
    {
        List<string> tokens = new();
        switch (domain)
        {
            case OpenAssetDomainKind.Flora:
                domainLabel = "生态物件";
                tokens.Add("plant");
                tokens.Add("foliage");
                if (SupportsSucculentFlora || IsAridWorld)
                {
                    tokens.Add("cactus");
                    tokens.Add("succulent");
                    tokens.Add("agave");
                    tokens.Add("desert");
                }
                else if (IsWetlandWorld)
                {
                    tokens.Add("reed");
                    tokens.Add("marsh");
                    tokens.Add("grass");
                }
                else if (IsCoastalWorld)
                {
                    tokens.Add("palm");
                    tokens.Add("tree");
                    tokens.Add("tropical");
                }
                else
                {
                    tokens.Add("tree");
                    tokens.Add("shrub");
                    tokens.Add("bush");
                }

                break;
            case OpenAssetDomainKind.Mobility:
                domainLabel = "交通道具";
                tokens.Add("vehicle");
                tokens.Add("transport");
                if (MobilityTheme == "automotive" || VehicleDensity > 0.28f || IsUrbanWorld)
                {
                    tokens.Add("car");
                    tokens.Add("truck");
                    tokens.Add("van");
                    tokens.Add("bus");
                    tokens.Add("street");
                }
                else
                {
                    tokens.Add("cart");
                    tokens.Add("wagon");
                    tokens.Add("carriage");
                }

                break;
            case OpenAssetDomainKind.Iconic:
                domainLabel = "标志物";
                tokens.Add("statue");
                tokens.Add("sculpture");
                tokens.Add("monument");
                if (PrefersClassicalSculpture || ClassicalBias > 0.24f)
                {
                    tokens.Add("marble");
                    tokens.Add("roman");
                    tokens.Add("goddess");
                    tokens.Add("column");
                }

                if (PreferMonuments || Monumentality > 0.42f)
                {
                    tokens.Add("obelisk");
                    tokens.Add("pillar");
                    tokens.Add("tower");
                }

                break;
            case OpenAssetDomainKind.Creature:
                domainLabel = "生物原型";
                tokens.Add("animal");
                tokens.Add("creature");
                if (SupportsFlyingCreatures())
                {
                    tokens.Add("bird");
                    tokens.Add("eagle");
                    tokens.Add("owl");
                    tokens.Add("hawk");
                }

                if (IsAridWorld)
                {
                    tokens.Add("lizard");
                }
                else if (ForestBias + MeadowBias > 0.95f)
                {
                    tokens.Add("deer");
                    tokens.Add("wolf");
                }
                else
                {
                    tokens.Add("boar");
                }

                break;
            default:
                domainLabel = "综合参考";
                tokens.Add("prop");
                break;
        }

        return tokens;
    }

    private OpenAssetReference SelectBestOpenAssetReference(List<PolyHavenModelAssetData> assets, OpenAssetDomainKind domain, string domainLabel, List<string> desiredTokens)
    {
        OpenAssetReference best = null;
        float bestScore = float.MinValue;
        for (int i = 0; i < assets.Count; i++)
        {
            PolyHavenModelAssetData asset = assets[i];
            float score = ScoreOpenAsset(asset, domain, desiredTokens);
            if (score <= bestScore)
            {
                continue;
            }

            bestScore = score;
            best = new OpenAssetReference
            {
                Domain = domain,
                DomainLabel = domainLabel,
                Id = asset.id,
                Name = string.IsNullOrWhiteSpace(asset.name) ? asset.id : asset.name,
                ThumbnailUrl = asset.thumbnail_url,
                Categories = asset.categories ?? Array.Empty<string>(),
                Tags = asset.tags ?? Array.Empty<string>(),
                Score = score,
                DownloadCount = Mathf.Max(0, asset.download_count),
                NormalizedTokens = BuildOpenAssetTokenCorpus(asset)
            };
        }

        return bestScore >= 1.45f ? best : null;
    }

    private float ScoreOpenAsset(PolyHavenModelAssetData asset, OpenAssetDomainKind domain, List<string> desiredTokens)
    {
        HashSet<string> corpus = BuildOpenAssetTokenCorpus(asset);
        if (!AssetCorpusMatchesDomain(corpus, domain))
        {
            return float.MinValue;
        }

        float score = Mathf.Log(1f + Mathf.Max(0, asset.download_count)) * 0.16f;
        for (int i = 0; i < desiredTokens.Count; i++)
        {
            string desired = NormalizeAssetToken(desiredTokens[i]);
            if (string.IsNullOrWhiteSpace(desired))
            {
                continue;
            }

            if (corpus.Contains(desired))
            {
                score += 2.4f;
                continue;
            }

            foreach (string token in corpus)
            {
                if (token.Contains(desired) || desired.Contains(token))
                {
                    score += 0.72f;
                    break;
                }
            }
        }

        if (domain == OpenAssetDomainKind.Iconic && HasAnyToken(corpus, "marble", "statue", "sculpture", "monument"))
        {
            score += 0.8f;
        }

        if (domain == OpenAssetDomainKind.Mobility && HasAnyToken(corpus, "car", "truck", "vehicle", "cart", "wagon"))
        {
            score += 0.7f;
        }

        if (domain == OpenAssetDomainKind.Creature && HasAnyToken(corpus, "bird", "animal", "creature", "owl", "eagle", "lizard", "wolf", "deer"))
        {
            score += 0.9f;
        }

        return score;
    }

    private static bool AssetCorpusMatchesDomain(HashSet<string> corpus, OpenAssetDomainKind domain)
    {
        return domain switch
        {
            OpenAssetDomainKind.Flora => HasAnyToken(corpus, "plant", "tree", "shrub", "bush", "cactus", "succulent", "reed", "grass", "palm"),
            OpenAssetDomainKind.Mobility => HasAnyToken(corpus, "vehicle", "car", "truck", "bus", "van", "cart", "wagon", "carriage"),
            OpenAssetDomainKind.Iconic => HasAnyToken(corpus, "statue", "sculpture", "monument", "column", "pillar", "obelisk", "tower"),
            OpenAssetDomainKind.Creature => HasAnyToken(corpus, "animal", "creature", "bird", "eagle", "owl", "hawk", "lizard", "wolf", "deer", "boar"),
            _ => true
        };
    }

    private static HashSet<string> BuildOpenAssetTokenCorpus(PolyHavenModelAssetData asset)
    {
        HashSet<string> tokens = new();
        AddNormalizedTokens(tokens, asset.id);
        AddNormalizedTokens(tokens, asset.name);
        AddNormalizedTokens(tokens, asset.categories);
        AddNormalizedTokens(tokens, asset.tags);
        return tokens;
    }

    private static void AddNormalizedTokens(HashSet<string> destination, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        List<string> tokens = TokenizeAssetText(value);
        for (int i = 0; i < tokens.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(tokens[i]))
            {
                destination.Add(tokens[i]);
            }
        }
    }

    private static void AddNormalizedTokens(HashSet<string> destination, string[] values)
    {
        if (values == null)
        {
            return;
        }

        for (int i = 0; i < values.Length; i++)
        {
            AddNormalizedTokens(destination, values[i]);
        }
    }

    private static List<string> TokenizeAssetText(string value)
    {
        List<string> tokens = new();
        if (string.IsNullOrWhiteSpace(value))
        {
            return tokens;
        }

        StringBuilder builder = new();
        string lower = value.ToLowerInvariant();
        for (int i = 0; i < lower.Length; i++)
        {
            char c = lower[i];
            if (char.IsLetterOrDigit(c))
            {
                builder.Append(c);
            }
            else if (builder.Length > 0)
            {
                tokens.Add(builder.ToString());
                builder.Length = 0;
            }
        }

        if (builder.Length > 0)
        {
            tokens.Add(builder.ToString());
        }

        return tokens;
    }

    private static string NormalizeAssetToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return string.Empty;
        }

        List<string> parts = TokenizeAssetText(token);
        return parts.Count > 0 ? parts[0] : string.Empty;
    }

    private static bool HasAnyToken(HashSet<string> corpus, params string[] tokens)
    {
        for (int i = 0; i < tokens.Length; i++)
        {
            if (corpus.Contains(NormalizeAssetToken(tokens[i])))
            {
                return true;
            }
        }

        return false;
    }

    private static List<PolyHavenModelAssetData> ParsePolyHavenModelAssets(string json)
    {
        List<PolyHavenModelAssetData> assets = new();
        List<KeyValuePair<string, string>> entries = ParseTopLevelJsonObjectEntries(json);
        for (int i = 0; i < entries.Count; i++)
        {
            PolyHavenModelAssetData asset = DeserializePolyHavenModelAsset(entries[i].Key, entries[i].Value);
            if (asset != null && !string.IsNullOrWhiteSpace(asset.id))
            {
                assets.Add(asset);
            }
        }

        return assets;
    }

    private static PolyHavenModelAssetData DeserializePolyHavenModelAsset(string id, string valueJson)
    {
        if (string.IsNullOrWhiteSpace(valueJson) || valueJson.Length < 2 || valueJson[0] != '{')
        {
            return null;
        }

        string escapedId = id.Replace("\\", "\\\\").Replace("\"", "\\\"");
        string mergedJson = valueJson.Length > 2
            ? $"{{\"id\":\"{escapedId}\",{valueJson.Substring(1)}"
            : $"{{\"id\":\"{escapedId}\"}}";
        return JsonUtility.FromJson<PolyHavenModelAssetData>(mergedJson);
    }

    private static List<KeyValuePair<string, string>> ParseTopLevelJsonObjectEntries(string json)
    {
        List<KeyValuePair<string, string>> entries = new();
        if (string.IsNullOrWhiteSpace(json))
        {
            return entries;
        }

        int index = 0;
        SkipJsonWhitespace(json, ref index);
        if (index >= json.Length || json[index] != '{')
        {
            return entries;
        }

        index++;
        while (index < json.Length)
        {
            SkipJsonWhitespace(json, ref index);
            if (index >= json.Length || json[index] == '}')
            {
                break;
            }

            string key = ReadJsonString(json, ref index);
            SkipJsonWhitespace(json, ref index);
            if (index >= json.Length || json[index] != ':')
            {
                break;
            }

            index++;
            SkipJsonWhitespace(json, ref index);
            int valueStart = index;
            SkipJsonValue(json, ref index);
            string valueJson = json.Substring(valueStart, Mathf.Max(0, index - valueStart));
            entries.Add(new KeyValuePair<string, string>(key, valueJson));

            SkipJsonWhitespace(json, ref index);
            if (index < json.Length && json[index] == ',')
            {
                index++;
            }
        }

        return entries;
    }

    private static void SkipJsonWhitespace(string json, ref int index)
    {
        while (index < json.Length && char.IsWhiteSpace(json[index]))
        {
            index++;
        }
    }

    private static string ReadJsonString(string json, ref int index)
    {
        if (index >= json.Length || json[index] != '"')
        {
            return string.Empty;
        }

        index++;
        StringBuilder builder = new();
        while (index < json.Length)
        {
            char c = json[index++];
            if (c == '\\')
            {
                if (index >= json.Length)
                {
                    break;
                }

                char escaped = json[index++];
                builder.Append(escaped switch
                {
                    '"' => '"',
                    '\\' => '\\',
                    '/' => '/',
                    'b' => '\b',
                    'f' => '\f',
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    _ => escaped
                });
                continue;
            }

            if (c == '"')
            {
                break;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    private static void SkipJsonValue(string json, ref int index)
    {
        if (index >= json.Length)
        {
            return;
        }

        char c = json[index];
        if (c == '"')
        {
            ReadJsonString(json, ref index);
            return;
        }

        if (c == '{' || c == '[')
        {
            SkipJsonEnclosed(json, ref index, c == '{' ? '}' : ']');
            return;
        }

        while (index < json.Length)
        {
            c = json[index];
            if (c == ',' || c == '}' || c == ']')
            {
                break;
            }

            index++;
        }
    }

    private static void SkipJsonEnclosed(string json, ref int index, char closingChar)
    {
        char openingChar = json[index];
        int depth = 0;
        while (index < json.Length)
        {
            char c = json[index];
            if (c == '"')
            {
                ReadJsonString(json, ref index);
                continue;
            }

            if (c == openingChar)
            {
                depth++;
            }
            else if (c == closingChar)
            {
                depth--;
                index++;
                if (depth <= 0)
                {
                    return;
                }

                continue;
            }

            index++;
        }
    }

    private bool HasOpenAssetToken(params string[] tokens)
    {
        if (activeOpenAssetReference?.NormalizedTokens == null)
        {
            return false;
        }

        for (int i = 0; i < tokens.Length; i++)
        {
            string normalized = NormalizeAssetToken(tokens[i]);
            if (!string.IsNullOrWhiteSpace(normalized) && activeOpenAssetReference.NormalizedTokens.Contains(normalized))
            {
                return true;
            }
        }

        return false;
    }

    private bool OpenAssetSuggestsSucculentFlora()
    {
        return HasOpenAssetToken("cactus", "succulent", "agave");
    }

    private bool OpenAssetSuggestsWetlandFlora()
    {
        return HasOpenAssetToken("reed", "marsh", "grass", "wetland");
    }

    private bool OpenAssetSuggestsUrbanPlanter()
    {
        return HasOpenAssetToken("planter", "street", "urban", "pot");
    }

    private bool OpenAssetSuggestsAutomotiveVehicle()
    {
        return HasOpenAssetToken("vehicle", "car", "truck", "bus", "van");
    }

    private bool OpenAssetSuggestsHeavyVehicle()
    {
        return HasOpenAssetToken("truck", "bus", "van");
    }

    private bool OpenAssetSuggestsCartVehicle()
    {
        return HasOpenAssetToken("cart", "wagon", "carriage");
    }

    private bool OpenAssetSuggestsIconicStatue()
    {
        return HasOpenAssetToken("statue", "sculpture", "monument", "figurine", "goddess");
    }

    private bool OpenAssetSuggestsColumnMonument()
    {
        return HasOpenAssetToken("column", "pillar", "obelisk", "tower");
    }

    private bool OpenAssetSuggestsAerialCreature()
    {
        return HasOpenAssetToken("bird", "eagle", "owl", "hawk", "wing");
    }

    private bool OpenAssetSuggestsCrawlerCreature()
    {
        return HasOpenAssetToken("lizard", "reptile", "monitor");
    }

    private bool OpenAssetSuggestsAntlerCreature()
    {
        return HasOpenAssetToken("deer", "stag", "antler");
    }

    private bool OpenAssetSuggestsLupineCreature()
    {
        return HasOpenAssetToken("wolf", "canine", "dog");
    }

    private bool OpenAssetSuggestsTuskCreature()
    {
        return HasOpenAssetToken("boar", "pig", "tusk");
    }

    private bool OpenAssetBoostsObjectPrecision()
    {
        return activeOpenAssetReference != null && activeOpenAssetReference.Score >= 3.4f;
    }
}
