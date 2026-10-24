using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    // All textures here are synthesized from the aggregate recipe. No imported
    // thumbnail or source photo is retained, displayed, or used as a material.
    private void ApplyAlbumDreamPalette()
    {
        if (!IsAlbumDreamWorld || backroomsMaterials.Count < 6) return;
        AlbumDreamProfile profile = keywordProfile.albumDream;
        Color primary = AlbumDreamColor(profile, 0);
        Color secondary = AlbumDreamColor(profile, 1);
        Color accent = AlbumDreamColor(profile, 2);
        float distortion = profile.distortion;
        SetAlbumDreamMaterial(0, Color.Lerp(new Color(0.73f, 0.70f, 0.66f), primary, 0.52f));
        SetAlbumDreamMaterial(1, Color.Lerp(new Color(0.15f, 0.14f, 0.17f), secondary, 0.28f));
        SetAlbumDreamMaterial(2, Color.Lerp(new Color(0.65f, 0.63f, 0.70f), accent, 0.30f));
        SetAlbumDreamMaterial(3, Color.Lerp(new Color(0.07f, 0.06f, 0.10f), primary, 0.11f));
        Color lamp = Color.Lerp(new Color(0.88f, 0.90f, 0.86f), secondary, 0.36f + distortion * 0.13f);
        SetAlbumDreamMaterial(4, lamp);
        SetAlbumDreamMaterial(5, Color.Lerp(new Color(0.10f, 0.08f, 0.14f), accent, 0.25f));
        backroomsMaterials[4].SetColor("_EmissionColor", lamp * 1.25f);

        Texture2D wallpaper = CreateAlbumDreamSurface(profile, false);
        Texture2D floor = CreateAlbumDreamSurface(profile, true);
        backroomsMaterials[0].mainTexture = wallpaper;
        backroomsMaterials[1].mainTexture = floor;
        if (backroomsMaterials[0].HasProperty("_BaseMap")) backroomsMaterials[0].SetTexture("_BaseMap", wallpaper);
        if (backroomsMaterials[1].HasProperty("_BaseMap")) backroomsMaterials[1].SetTexture("_BaseMap", floor);
        if (backroomsRoot != null) backroomsRoot.name = "Album dream / abstract remembered rooms";
    }

    private void SetAlbumDreamMaterial(int materialIndex, Color color)
    {
        Material material = backroomsMaterials[materialIndex];
        material.color = color;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
    }

    private static Color AlbumDreamColor(AlbumDreamProfile profile, int index) =>
        new Color(profile.paletteR[index], profile.paletteG[index], profile.paletteB[index], 1f);

    private Texture2D CreateAlbumDreamSurface(AlbumDreamProfile profile, bool floor)
    {
        const int size = 64;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGB24, true)
        {
            name = floor ? "Dream aggregate contour weave" : "Dream aggregate memory wallpaper",
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
            anisoLevel = 4
        };
        Color[] pixels = new Color[size * size];
        int seed = profile.signature;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            // A mirrored shear and modular permutation intentionally destroy
            // photographic arrangement while preserving coarse visual rhythm.
            int gx = x / 8, gy = y / 8;
            int warp = Mathf.FloorToInt(Mathf.Sin(gy * 1.31f) * profile.distortion * 3f);
            int cell = ((gy * 3 + gx + 32) & 7) * 8 + ((gx * 5 + warp + 32) & 7);
            int next = (cell + (floor ? 8 : 1)) % 64;
            float level = profile.spatialLuma[cell] / 3f;
            float edge = Mathf.Abs(profile.spatialLuma[cell] - profile.spatialLuma[next]) / 3f;
            float grain = (BackroomsTopology.Hash(seed, x, y, floor ? 713 : 719) & 255) / 255f;
            float border = x % 8 < 1 || y % 8 < 1 ? edge * 0.16f : 0f;
            float intensity = (floor ? 0.62f : 0.72f) + level * 0.15f + grain * 0.09f - border;
            Color palette = AlbumDreamColor(profile, profile.spatialPalette[cell]);
            Color tint = Color.Lerp(Color.white, palette, floor ? 0.18f : 0.28f);
            pixels[y * size + x] = tint * intensity;
        }
        texture.SetPixels(pixels);
        texture.Apply(true, true);
        backroomsTextures.Add(texture);
        return texture;
    }

    private void AddAlbumDreamRoomDetails(BackroomsMeshBuilder mesh, BackroomsTopology.Key address, int x, int z)
    {
        if (!IsAlbumDreamWorld) return;
        AlbumDreamProfile profile = keywordProfile.albumDream;
        long globalX = address.X * BackroomsTopology.RoomsPerChunk + x;
        long globalZ = address.Z * BackroomsTopology.RoomsPerChunk + z;
        ulong variation = BackroomsTopology.Hash(worldSeed ^ profile.signature, globalX, globalZ, 727);
        float distortion = profile.distortion;
        Vector3 center = new Vector3((x + 0.5f) * BackroomsRoomSize, 0f, (z + 0.5f) * BackroomsRoomSize);
        float side = (variation & 1) == 0 ? -1f : 1f;
        float rear = (variation & 2) == 0 ? -1f : 1f;
        Vector3 memory = center + new Vector3(side * 0.87f, 0.72f, rear * 1.14f);
        float width = 0.56f;
        float height = 0.56f + profile.contrast * 0.10f;
        float shift = ((variation >> 4) & 255) / 255f - 0.5f;

        // A disconnected, uneven picture frame encloses coarse displaced blocks.
        // The entire frame stays in a corner: |x-center.x| >= 0.56, outside the
        // central 0.82m door-to-door cross. Every added element is noncollidable.
        mesh.Box(memory + new Vector3(0f, 0f, rear * 0.018f), new Vector3(width, height, 0.035f), 5, false);
        mesh.Box(memory + new Vector3(-width * 0.5f, 0f, 0f), new Vector3(0.027f, height + 0.05f, 0.045f), 3, false);
        mesh.Box(memory + new Vector3(width * 0.5f, shift * 0.10f * distortion, 0f), new Vector3(0.027f, height + 0.05f, 0.045f), 3, false);
        mesh.Box(memory + new Vector3(shift * 0.07f * distortion, height * 0.5f, 0f), new Vector3(width, 0.025f, 0.045f), 4, false);
        mesh.Box(memory + new Vector3(0f, -height * 0.5f, 0f), new Vector3(width, 0.025f, 0.045f), 3, false);
        int start = (int)((variation >> 12) % 64);
        for (int row = 0; row < 2; row++)
        for (int column = 0; column < 4; column++)
        {
            int cell = (start + column * 5 + row * 24) % 64;
            float level = profile.spatialLuma[cell] / 3f;
            float yShift = (level - 0.5f) * 0.075f * distortion;
            float depth = 0.017f + level * 0.065f * distortion;
            Vector3 position = memory + new Vector3((column - 1.5f) * 0.124f,
                (row - 0.5f) * height * 0.42f + yShift, -rear * (0.029f + depth * 0.5f));
            int palette = profile.spatialPalette[cell];
            int material = level < 0.2f ? 5 : palette == 0 ? 0 : palette == 1 ? 1 : 2;
            mesh.Box(position, new Vector3(0.104f, height * (0.23f + level * 0.15f), depth), material, false);
        }

        // A suspended incomplete arch repeats with the measured symmetry. It is
        // entirely above normal doorway clearance, regardless of distortion.
        if (variation % 3 != 0 || profile.symmetry > 0.8f)
        {
            float archY = BackroomsCeilingHeight - 0.13f;
            float spacing = 0.20f + profile.edgeComplexity * 0.12f;
            Vector3 arch = center + new Vector3(-side * 0.83f, archY, -rear * 0.83f);
            mesh.Box(arch + new Vector3(-spacing, -0.04f, 0f), new Vector3(0.025f, 0.16f, 0.035f), 4, false);
            mesh.Box(arch + new Vector3(spacing, -0.025f + shift * distortion * 0.06f, 0.025f), new Vector3(0.025f, 0.13f, 0.035f), 3, false);
            mesh.Box(arch + new Vector3(shift * distortion * 0.13f, 0.045f, 0f), new Vector3(spacing * 2f, 0.025f, 0.035f), 4, false);
        }

        // Three contour ribs echo the coarse light/dark pattern; they are abstract
        // geometry and deliberately do not reconstruct a person or other object.
        for (int rib = 0; rib < 3; rib++)
        {
            int cell = (start + rib * 17) % 64;
            float heightRib = 0.08f + profile.spatialLuma[cell] / 3f * (0.22f + distortion * 0.19f);
            Vector3 position = center + new Vector3(-side * (0.70f + rib * 0.14f), heightRib * 0.5f + 0.06f,
                rear * (0.92f + Mathf.Sin(cell) * distortion * 0.06f));
            mesh.Box(position, new Vector3(0.045f + profile.edgeComplexity * 0.035f, heightRib, 0.06f), 5, false);
        }
    }

    private void UpdateAlbumDreamAtmosphere()
    {
        if (!IsAlbumDreamWorld) return;
        AlbumDreamProfile profile = keywordProfile.albumDream;
        Color primary = AlbumDreamColor(profile, 0);
        Color secondary = AlbumDreamColor(profile, 1);
        RenderSettings.ambientLight = Color.Lerp(new Color(0.29f, 0.27f, 0.33f), primary * 0.48f, 0.34f);
        RenderSettings.ambientIntensity = 0.68f;
        RenderSettings.fogStartDistance = Mathf.Lerp(3.8f, 2.6f, profile.distortion);
        RenderSettings.fogEndDistance = Mathf.Lerp(14f, 9.5f, profile.distortion);
        RenderSettings.fogColor = Color.Lerp(new Color(0.045f, 0.035f, 0.065f), secondary * 0.12f, 0.55f);
        if (playerCamera != null) playerCamera.backgroundColor = RenderSettings.fogColor;
    }

    private void UpdateAlbumDreamLocalLights()
    {
        if (!IsAlbumDreamWorld) return;
        AlbumDreamProfile profile = keywordProfile.albumDream;
        float speed = 0.27f + profile.edgeComplexity * 0.16f;
        for (int i = 0; i < backroomsLights.Count; i++)
        {
            Light light = backroomsLights[i];
            Color remembered = AlbumDreamColor(profile, i % 3);
            light.color = Color.Lerp(new Color(0.92f, 0.90f, 0.97f), remembered, 0.24f + profile.distortion * 0.18f);
            // A slow breathing period (>= 14 seconds), never a rapid flash.
            light.intensity = 0.66f + Mathf.Sin(worldAge * speed + i * 1.31f) * (0.025f + profile.distortion * 0.055f);
        }
    }
}
