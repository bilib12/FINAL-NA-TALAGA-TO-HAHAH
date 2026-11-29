using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

public sealed class ArcadeSpaceShooter : MonoBehaviour
{
    private const float PlayerSpeed = 9.5f;
    private const float DashSpeed = 20f;
    private const float DashDuration = 0.17f;
    private const float DashCooldown = 0.85f;

    // Invulnerability runs for the whole dash plus this much afterwards. The grace is
    // the important part: without it you could dash through a rock and still be
    // overlapping it the instant the i-frames expired, which reads as the dodge
    // simply not working.
    private const float DashInvulnerabilityGrace = 0.35f;
    private const float DashTrailInterval = 0.028f;
    private const float FallbackLoopDistance = 126f;
    private const float PlayfieldMargin = 0.55f;
    private const float SpawnMargin = 1.8f;
    // A level is a fixed minute: 57 seconds of waves, then a three second lull with
    // the boss warning on screen, then the boss itself.
    private const float WaveDuration = 57f;
    private const float IntermissionDuration = 3f;
    private const float BossEntryDuration = 1.6f;
    private const int MaxLevel = 3;
    private const int MaxStatLevel = 4;
    private const int MaxLives = 3;
    private const float DamageFlashRate = 11f;
    private const float DamageFlashDuration = 1.2f;
    private const float PlayerHitRadius = 0.35f;
    private const int SuperSamples = 4;

    // The two difficulty dials. ToughnessPerLevel multiplies hostile ship health each
    // level (1x / 1.85x / 2.7x), ApproachSpeedPerLevel is added to closing speed in
    // world units per second on top of the faster world scroll. Together they make a
    // level-three rock arrive about twice as fast and a level-three Commander take
    // nearly three times the firepower.
    private const float ToughnessPerLevel = 0.85f;
    private const float ApproachSpeedPerLevel = 1.1f;
    private const float BossBulletSpeedPerLevel = 0.1f;

    // All health and damage is held in tenths of a point. Nothing displays a raw
    // number - enemies have no bars and the boss bar is a fraction - so the finer
    // unit costs nothing and stops integer rounding from wrecking the damage split
    // below at low upgrade levels.
    private const float DamageScale = 10f;

    // Extra streams widen coverage, they do not multiply single-target damage. Four
    // streams deal 1.9x the damage of one between them, not 4x. Without this the
    // upgrade stats stack multiplicatively and a maxed player erases a boss in under
    // a second.
    private const float ExtraStreamDamage = 0.3f;

    // Flat damage added per level so an unlucky player roughly tracks the 1x/1.85x/2.7x
    // enemy toughness curve instead of falling off it.
    private const float DamagePerLevel = 0.75f;

    // The playfield is a fixed box of CameraSize half-height by TargetAspect. These
    // two are the shape dials: CameraSize is how much world fits top to bottom (a
    // taller view means a longer runway and more reaction time), TargetAspect is how
    // wide that view is relative to its height. Together they currently give a
    // 14.4 x 15.6 unit box - the width you settled on, with a much longer runway so
    // hostiles take noticeably longer to reach you.
    private const float TargetAspect = 0.92f;
    private const float CameraSize = 7.8f;

    // Upgrades are deliberately scarce: a kill almost never drops one, and the timed
    // fallback is slow, so each pickup is an event rather than a steady drip.
    // Weapons expire, so they are the common drop rather than the rare one.
    private const float PickupDropChance = 0.1f;
    private const float PickupTimerInterval = 15f;
    private const float PickupTimerAfterPickup = 11f;
    private const float PickupFirstDelay = 8f;

    // A fire type lasts this long, then the ship falls back to BULLET.
    private const float WeaponDuration = 10f;

    // Two guaranteed fire-rate drops per level, at these points in the minute. They
    // always appear; reaching them is the player's problem.
    private static readonly float[] FireRateDropTimes = { 16f, 38f };

    // Overload: charge per kill is capped so a Commander is worth five rocks, not
    // twenty, which keeps the meter slow however rich the wave is.
    private const float UltimateChargePerScore = 0.001f;
    private const float UltimateChargeCap = 0.05f;
    private const int UltimateDamage = 2000;

    private enum GamePhase
    {
        Wave,
        Intermission,
        Boss,
        Victory
    }

    // Pattern vocabulary taken from standard danmaku design: rings step by 360/n,
    // spirals are rings whose base angle advances each volley, walls leave exactly
    // one gap, and aimed fire is used sparingly because it leaves no safe spot.
    private enum BossPattern
    {
        AimedBurst,
        Ring,
        Spiral,
        WallGap,
        Summon,
        Charge
    }

    private enum WeaponType
    {
        Bullet,
        Laser,
        Flame,
        Plasma
    }

    private enum PickupKind
    {
        FireRate,
        MultiShot,
        Damage,
        Weapon,
        Repair,
        FullRepair
    }

    // Toughness tiers for the hostile ships. There are no health bars, so each tier
    // has to announce itself through size and colour instead.
    private enum ShipTier
    {
        Scout,
        Elite,
        Master,
        Commander
    }

    private readonly List<Enemy> enemies = new List<Enemy>();
    private readonly List<Shot> shots = new List<Shot>();
    private readonly List<Pickup> pickups = new List<Pickup>();
    private readonly List<AfterImage> afterImages = new List<AfterImage>();
    private readonly List<Sprite> asteroidSprites = new List<Sprite>();
    private readonly List<BackgroundLayer> backgroundLayers = new List<BackgroundLayer>();
    private readonly List<Object> generatedAssets = new List<Object>();

    private Camera gameCamera;
    private Transform player;
    private Transform scenePlayerShip;
    private SpriteRenderer[] playerRenderers;
    private Sprite playerSprite;
    private Sprite asteroidSprite;

    private Sprite bulletSprite;
    private Sprite laserSprite;
    private Sprite flameSprite;
    private Sprite plasmaSprite;
    private Sprite ratePickupSprite;
    private Sprite multiPickupSprite;
    private Sprite damagePickupSprite;
    private Sprite weaponPickupSprite;
    private Sprite repairPickupSprite;
    private Sprite fullRepairPickupSprite;

    private Color[] playerOriginalColors;
    private float damageFlashUntil;

    private readonly List<EnemyShot> enemyShots = new List<EnemyShot>();
    private Sprite enemyShotSprite;

    private GamePhase phase;
    private float phaseTimer;

    private GameObject bossObject;
    private Transform bossTransform;
    private SpriteRenderer[] bossRenderers;
    private Color[] bossOriginalColors;
    private BossPattern[] bossPatterns;
    private BossPattern bossPattern;
    private Color bossBulletTint;
    private string bossName = string.Empty;
    private int bossHealth;
    private int bossMaxHealth;
    private int bossScore;
    private float bossRadius;
    private float bossFlashUntil;
    private float bossEntryUntil;
    private float bossPatternUntil;
    private float bossNextAction;
    private float bossSpiralAngle;
    private float bossSwayPhase;

    private Texture2D bulletIcon;
    private Texture2D laserIcon;
    private Texture2D flameIcon;
    private Texture2D plasmaIcon;
    private Texture2D pipTexture;
    private Texture2D glowTexture;
    private Sprite glowSprite;
    private Sprite dashedRingSprite;

    private readonly List<StarLayer> starLayers = new List<StarLayer>();

    private Camera letterboxCamera;
    private int lastScreenWidth;
    private int lastScreenHeight;
    private float levelMessageUntil;
    private int lastLevel = 1;

    private float backgroundLoopDistance = FallbackLoopDistance;
    private float distanceTravelled;
    private float nextSpawnTime;
    private float nextShotTime;
    private float nextPickupTime;
    private float invulnerableUntil;
    private float upgradeMessageUntil;
    private string upgradeMessage = string.Empty;

    private float dashUntil;
    private float dashReadyAt;
    private float nextTrailTime;
    private Vector2 dashDirection = Vector2.up;

    private WeaponType weaponType;
    private float weaponExpiresAt;
    private float ultimateCharge;
    private int scheduledFireRateDrops;
    private int fireRateLevel;
    private int multiShotLevel;
    private int damageLevel;

    private int score;
    private int lives;
    private int level;
    private bool started;
    private bool paused;
    private bool gameOver;

    // The camera never moves in a vertical scroller, so the visible playfield is
    // fixed and every spawn, clamp and cull test is derived from these two values.
    private float HalfHeight => gameCamera.orthographicSize;

    private float HalfWidth => gameCamera.orthographicSize * gameCamera.aspect;

    // How fast the world slides downward past the ship. Everything hostile falls
    // at this rate plus a margin, so nothing ever appears to drift back upward.
    private float ScrollSpeed => 2.4f + level * 0.6f;

    private bool IsDashing => Time.time < dashUntil;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void StartGameInBuildScene()
    {
        if (SceneManager.GetActiveScene().name != "SampleScene" ||
            GameObject.Find("Arcade Space Shooter") != null)
        {
            return;
        }

        new GameObject("Arcade Space Shooter").AddComponent<ArcadeSpaceShooter>();
    }

    private void Awake()
    {
        gameCamera = Camera.main;
        if (gameCamera == null)
        {
            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            gameCamera = cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
        }

        gameCamera.orthographic = true;
        gameCamera.orthographicSize = CameraSize;
        gameCamera.transform.position = new Vector3(0f, 0f, -10f);
        gameCamera.transform.rotation = Quaternion.identity;
        gameCamera.backgroundColor = new Color(0.015f, 0.025f, 0.07f);

        ApplyLetterboxViewport();

        CreateSprites();
        StartNewGame();
    }

    // Crops the camera to a centred column of TargetAspect and parks a black,
    // render-nothing camera underneath so the bars either side stay clean.
    private void ApplyLetterboxViewport()
    {
        lastScreenWidth = Screen.width;
        lastScreenHeight = Screen.height;

        float windowAspect = Screen.height > 0 ? (float)Screen.width / Screen.height : TargetAspect;
        if (windowAspect > TargetAspect)
        {
            float width = TargetAspect / windowAspect;
            gameCamera.rect = new Rect((1f - width) * 0.5f, 0f, width, 1f);
        }
        else
        {
            float height = windowAspect / TargetAspect;
            gameCamera.rect = new Rect(0f, (1f - height) * 0.5f, 1f, height);
        }

        // Pin the aspect explicitly so HalfWidth never depends on the window shape.
        gameCamera.aspect = TargetAspect;

        if (letterboxCamera == null)
        {
            GameObject letterboxObject = new GameObject("Letterbox Camera");
            letterboxObject.transform.SetParent(transform, false);
            letterboxCamera = letterboxObject.AddComponent<Camera>();
            letterboxCamera.orthographic = true;
            letterboxCamera.clearFlags = CameraClearFlags.SolidColor;
            letterboxCamera.backgroundColor = Color.black;
            letterboxCamera.cullingMask = 0;
            letterboxCamera.depth = gameCamera.depth - 10f;
            letterboxCamera.rect = new Rect(0f, 0f, 1f, 1f);
        }
    }

    private void OnDestroy()
    {
        for (int i = 0; i < generatedAssets.Count; i++)
        {
            if (generatedAssets[i] != null)
            {
                Destroy(generatedAssets[i]);
            }
        }

        generatedAssets.Clear();
    }

    private T Track<T>(T asset) where T : Object
    {
        generatedAssets.Add(asset);
        return asset;
    }

    private Sprite MakeSprite(Texture2D texture, float pixelsPerUnit)
    {
        Track(texture);
        return Track(Sprite.Create(
            texture,
            new Rect(0f, 0f, texture.width, texture.height),
            new Vector2(0.5f, 0.5f),
            pixelsPerUnit));
    }

    private void CreateSprites()
    {
        GameObject shipObject = GameObject.Find("2DScifiFighterExcaliburTopViewMasterPrefab");
        if (shipObject != null)
        {
            scenePlayerShip = shipObject.transform;
            playerRenderers = scenePlayerShip.GetComponentsInChildren<SpriteRenderer>();
            for (int i = 0; i < playerRenderers.Length; i++)
            {
                if (playerRenderers[i].enabled && playerRenderers[i].sprite != null &&
                    playerRenderers[i].name.Contains("ExcaliburTopViewBlue"))
                {
                    playerSprite = playerRenderers[i].sprite;
                    break;
                }
            }
        }

        Sprite[] loadedSprites = Resources.FindObjectsOfTypeAll<Sprite>();
        for (int i = 0; i < loadedSprites.Length; i++)
        {
            Sprite candidate = loadedSprites[i];
            string textureName = candidate.texture != null ? candidate.texture.name : string.Empty;
            if (scenePlayerShip == null && playerSprite == null &&
                textureName.Contains("TopViewBlue") &&
                candidate.name.EndsWith("_2"))
            {
                playerSprite = candidate;
            }
        }

        // Everything already placed in the scene becomes scrolling scenery. Only the
        // rocks and interceptors spawned at the top edge are hostile, so the scenery
        // is dimmed and pushed behind the playfield to keep the two readable apart.
        SpriteRenderer[] sceneSprites = FindObjectsByType<SpriteRenderer>(FindObjectsInactive.Exclude);
        List<SpriteRenderer> nebulaRenderers = new List<SpriteRenderer>();
        for (int i = 0; i < sceneSprites.Length; i++)
        {
            SpriteRenderer sceneSprite = sceneSprites[i];
            if (IsPlayerPart(sceneSprite.transform))
            {
                continue;
            }

            if (sceneSprite.name.Contains("Nebula"))
            {
                sceneSprite.sortingOrder = -100;
                nebulaRenderers.Add(sceneSprite);
                continue;
            }

            if (sceneSprite.name.Contains("Earthlike") || sceneSprite.name.Contains("Primordial"))
            {
                Vector3 planetPosition = sceneSprite.transform.position;
                planetPosition.x = Mathf.Clamp(planetPosition.x, -HalfWidth * 0.8f, HalfWidth * 0.8f);
                sceneSprite.transform.position = planetPosition;
                sceneSprite.sortingOrder = -80;
                continue;
            }

            sceneSprite.sortingOrder = -50;
            Color sceneryColor = sceneSprite.color;
            sceneSprite.color = new Color(
                sceneryColor.r * 0.50f,
                sceneryColor.g * 0.56f,
                sceneryColor.b * 0.78f,
                sceneryColor.a);

            if (sceneSprite.name.Contains("Asteroid") && sceneSprite.sprite != null &&
                !asteroidSprites.Contains(sceneSprite.sprite))
            {
                asteroidSprites.Add(sceneSprite.sprite);
            }
        }

        for (int i = 0; i < nebulaRenderers.Count; i++)
        {
            backgroundLayers.Add(new BackgroundLayer(nebulaRenderers[i].transform));
        }

        backgroundLoopDistance = CalculateLoopDistance();

        for (int i = 0; i < sceneSprites.Length; i++)
        {
            SpriteRenderer sceneSprite = sceneSprites[i];
            if (backgroundLayers.Count == 0)
            {
                break;
            }

            if (IsPlayerPart(sceneSprite.transform))
            {
                continue;
            }

            int nearestLayer = 0;
            float nearestDistance = float.MaxValue;
            for (int j = 0; j < backgroundLayers.Count; j++)
            {
                float distance = Mathf.Abs(sceneSprite.transform.position.y - backgroundLayers[j].StartingY);
                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearestLayer = j;
                }
            }

            backgroundLayers[nearestLayer].AddDecoration(sceneSprite.transform);
        }

        if (asteroidSprites.Count > 0)
        {
            asteroidSprite = asteroidSprites[0];
        }

        if (playerSprite == null)
        {
            playerSprite = MakeSprite(
                CreatePolygonTexture(
                    new Vector2[] { new Vector2(0.5f, 1f), new Vector2(0.68f, 0.22f), new Vector2(0.5f, 0.36f), new Vector2(0.32f, 0.22f) },
                    new Color(0.2f, 0.9f, 1f),
                    64),
                64f);
        }

        CreateWeaponSprites();
        CreatePickupSprites();
        CreateIconTextures();
        CreateStarfield();

        if (asteroidSprite == null)
        {
            asteroidSprite = MakeSprite(CreateRockTexture(), 32f);
        }
    }

    // Each fire mode gets its own baked artwork so the four weapons are told apart at
    // a glance: a hard dot, a long bolt, a soft flare and a haloed orb.
    private void CreateWeaponSprites()
    {
        bulletSprite = MakeSprite(CreateCircleTexture(new Color(0.45f, 0.95f, 1f), 16), 16f);
        laserSprite = MakeSprite(CreateCapsuleTexture(new Color(0.65f, 1f, 0.72f), 16, 64), 64f);
        flameSprite = MakeSprite(
            CreateSoftCircleTexture(new Color(1f, 0.96f, 0.72f), new Color(1f, 0.36f, 0.12f), 32, 1.7f),
            32f);
        plasmaSprite = MakeSprite(CreateRingTexture(new Color(1f, 0.9f, 1f), new Color(0.78f, 0.36f, 1f), 32), 32f);

        // Hostile fire is a plain white dot so it can be tinted per boss and still
        // read clearly against the player's own coloured shots.
        enemyShotSprite = MakeSprite(CreateSoftCircleTexture(Color.white, new Color(1f, 1f, 1f, 0.9f), 24, 0.75f), 24f);
    }

    private void CreatePickupSprites()
    {
        ratePickupSprite = MakeSprite(
            CreatePolygonTexture(
                new Vector2[]
                {
                    new Vector2(0.50f, 0.98f), new Vector2(0.92f, 0.54f), new Vector2(0.66f, 0.54f),
                    new Vector2(0.66f, 0.06f), new Vector2(0.34f, 0.06f), new Vector2(0.34f, 0.54f),
                    new Vector2(0.08f, 0.54f)
                },
                Color.white,
                64),
            64f);

        multiPickupSprite = MakeSprite(
            CreatePolygonTexture(
                new Vector2[]
                {
                    new Vector2(0.50f, 0.98f), new Vector2(0.72f, 0.64f), new Vector2(0.61f, 0.10f),
                    new Vector2(0.50f, 0.28f), new Vector2(0.39f, 0.10f), new Vector2(0.28f, 0.64f)
                },
                Color.white,
                64),
            64f);

        damagePickupSprite = MakeSprite(
            CreatePolygonTexture(
                new Vector2[]
                {
                    new Vector2(0.50f, 0.98f), new Vector2(0.88f, 0.50f),
                    new Vector2(0.50f, 0.02f), new Vector2(0.12f, 0.50f)
                },
                Color.white,
                64),
            64f);

        weaponPickupSprite = MakeSprite(CreateRingTexture(Color.white, new Color(1f, 1f, 1f, 0.85f), 64), 64f);

        // A plain cross for the single repair, a crest for the full restore: different
        // silhouettes so the two never get confused mid-fight.
        repairPickupSprite = MakeSprite(
            CreatePolygonTexture(
                new Vector2[]
                {
                    new Vector2(0.38f, 0.96f), new Vector2(0.62f, 0.96f), new Vector2(0.62f, 0.62f),
                    new Vector2(0.96f, 0.62f), new Vector2(0.96f, 0.38f), new Vector2(0.62f, 0.38f),
                    new Vector2(0.62f, 0.04f), new Vector2(0.38f, 0.04f), new Vector2(0.38f, 0.38f),
                    new Vector2(0.04f, 0.38f), new Vector2(0.04f, 0.62f), new Vector2(0.38f, 0.62f)
                },
                Color.white,
                64),
            64f);

        fullRepairPickupSprite = MakeSprite(
            CreatePolygonTexture(
                new Vector2[]
                {
                    new Vector2(0.50f, 0.99f), new Vector2(0.92f, 0.80f), new Vector2(0.87f, 0.40f),
                    new Vector2(0.50f, 0.01f), new Vector2(0.13f, 0.40f), new Vector2(0.08f, 0.80f)
                },
                Color.white,
                64),
            64f);
    }

    // Flat white silhouettes drawn in the HUD and tinted per weapon, so the player
    // can recognise the current fire type by shape as well as colour.
    private void CreateIconTextures()
    {
        bulletIcon = Track(CreatePolygonTexture(
            new Vector2[]
            {
                new Vector2(0.50f, 0.96f), new Vector2(0.70f, 0.70f), new Vector2(0.70f, 0.10f),
                new Vector2(0.30f, 0.10f), new Vector2(0.30f, 0.70f)
            },
            Color.white,
            64));

        laserIcon = Track(CreatePolygonTexture(
            new Vector2[]
            {
                new Vector2(0.50f, 1.00f), new Vector2(0.62f, 0.76f), new Vector2(0.62f, 0.24f),
                new Vector2(0.50f, 0.00f), new Vector2(0.38f, 0.24f), new Vector2(0.38f, 0.76f)
            },
            Color.white,
            64));

        flameIcon = Track(CreatePolygonTexture(
            new Vector2[]
            {
                new Vector2(0.50f, 1.00f), new Vector2(0.70f, 0.64f), new Vector2(0.64f, 0.46f),
                new Vector2(0.80f, 0.32f), new Vector2(0.72f, 0.12f), new Vector2(0.50f, 0.02f),
                new Vector2(0.28f, 0.12f), new Vector2(0.20f, 0.32f), new Vector2(0.36f, 0.46f),
                new Vector2(0.30f, 0.64f)
            },
            Color.white,
            64));

        plasmaIcon = Track(CreateRingTexture(Color.white, new Color(1f, 1f, 1f, 0.9f), 64));
        pipTexture = Track(CreateCircleTexture(Color.white, 32));
        glowTexture = Track(CreateGlowTexture(96, 2.1f));
        glowSprite = Track(Sprite.Create(glowTexture, new Rect(0f, 0f, 96f, 96f), new Vector2(0.5f, 0.5f), 96f));
        dashedRingSprite = MakeSprite(CreateDashedRingTexture(96, 6), 96f);
    }

    // Three tiles of stars at different densities and scroll rates, sitting between
    // the authored nebulas and the debris. The nebulas alone all moved at one speed;
    // the parallax is what gives the backdrop depth.
    private void CreateStarfield()
    {
        float width = HalfWidth * 2f;
        float height = HalfHeight * 2f;
        int textureWidth = 384;
        int textureHeight = Mathf.RoundToInt(textureWidth * (height / width));

        CreateStarLayer(textureWidth, textureHeight, width, height, 150, 1.1f, 0.4f, 0.35f, -95);
        CreateStarLayer(textureWidth, textureHeight, width, height, 70, 1.8f, 0.7f, 0.62f, -93);
        CreateStarLayer(textureWidth, textureHeight, width, height, 30, 2.9f, 1f, 0.95f, -91);
    }

    private void CreateStarLayer(int textureWidth, int textureHeight, float width, float height,
        int count, float starRadius, float brightness, float parallax, int sortingOrder)
    {
        Sprite sprite = MakeSprite(
            CreateStarTexture(textureWidth, textureHeight, count, starRadius, brightness),
            textureWidth / width);

        Transform[] tiles = new Transform[2];
        for (int i = 0; i < tiles.Length; i++)
        {
            GameObject tileObject = new GameObject("Starfield");
            tileObject.transform.SetParent(transform, false);
            tileObject.transform.position = new Vector3(0f, height * i, 0f);
            SpriteRenderer renderer = tileObject.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.sortingOrder = sortingOrder;
            renderer.color = new Color(1f, 1f, 1f, 0.92f);
            tiles[i] = tileObject.transform;
        }

        starLayers.Add(new StarLayer(tiles, parallax, height));
    }

    private bool IsPlayerPart(Transform candidate)
    {
        return scenePlayerShip != null &&
            (candidate == scenePlayerShip || candidate.IsChildOf(scenePlayerShip));
    }

    // The nebulas are authored as an evenly spaced vertical stack. Deriving the loop
    // length from their real spacing keeps the wrap seamless instead of trusting a
    // hard-coded constant that only matched the original scene by luck.
    private float CalculateLoopDistance()
    {
        if (backgroundLayers.Count < 2)
        {
            return FallbackLoopDistance;
        }

        float lowest = float.MaxValue;
        float highest = float.MinValue;
        for (int i = 0; i < backgroundLayers.Count; i++)
        {
            lowest = Mathf.Min(lowest, backgroundLayers[i].StartingY);
            highest = Mathf.Max(highest, backgroundLayers[i].StartingY);
        }

        float spacing = (highest - lowest) / (backgroundLayers.Count - 1);
        return (highest - lowest) + spacing;
    }

    private static bool IsInsidePolygon(Vector2 point, Vector2[] vertices)
    {
        bool inside = false;
        for (int i = 0, j = vertices.Length - 1; i < vertices.Length; j = i++)
        {
            if ((vertices[i].y > point.y) != (vertices[j].y > point.y) &&
                point.x < (vertices[j].x - vertices[i].x) *
                (point.y - vertices[i].y) / (vertices[j].y - vertices[i].y) + vertices[i].x)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    // Every generated shape is supersampled 4x4 and resolved into the alpha channel.
    // The previous binary inside/outside test is what made the icons look jagged once
    // they were scaled up in the HUD; coverage antialiasing fixes all of them at once.
    private static Texture2D CreatePolygonTexture(Vector2[] vertices, Color color, int size)
    {
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Color[] pixels = new Color[size * size];
        float step = 1f / (size * SuperSamples);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int hits = 0;
                for (int sy = 0; sy < SuperSamples; sy++)
                {
                    for (int sx = 0; sx < SuperSamples; sx++)
                    {
                        Vector2 point = new Vector2(
                            (x * SuperSamples + sx + 0.5f) * step,
                            (y * SuperSamples + sy + 0.5f) * step);
                        if (IsInsidePolygon(point, vertices))
                        {
                            hits++;
                        }
                    }
                }

                float coverage = hits / (float)(SuperSamples * SuperSamples);
                pixels[y * size + x] = new Color(color.r, color.g, color.b, color.a * coverage);
            }
        }

        texture.SetPixels(pixels);
        texture.filterMode = FilterMode.Bilinear;
        texture.Apply();
        return texture;
    }

    private static Texture2D CreateCircleTexture(Color color, int size)
    {
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Color[] pixels = new Color[size * size];
        Vector2 center = new Vector2(size * 0.5f, size * 0.5f);
        float radius = size * 0.44f;
        float sample = 1f / SuperSamples;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int hits = 0;
                for (int sy = 0; sy < SuperSamples; sy++)
                {
                    for (int sx = 0; sx < SuperSamples; sx++)
                    {
                        Vector2 point = new Vector2(x + (sx + 0.5f) * sample, y + (sy + 0.5f) * sample);
                        if (Vector2.Distance(point, center) <= radius)
                        {
                            hits++;
                        }
                    }
                }

                float coverage = hits / (float)(SuperSamples * SuperSamples);
                pixels[y * size + x] = new Color(color.r, color.g, color.b, color.a * coverage);
            }
        }

        texture.SetPixels(pixels);
        texture.filterMode = FilterMode.Bilinear;
        texture.Apply();
        return texture;
    }

    // Soft white halo, used behind pickups and behind the weapon icon in the HUD.
    private static Texture2D CreateGlowTexture(int size, float power)
    {
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Color[] pixels = new Color[size * size];
        Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        float radius = size * 0.5f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float t = Vector2.Distance(new Vector2(x, y), center) / radius;
                float alpha = t >= 1f ? 0f : Mathf.Pow(1f - t, power);
                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }

        texture.SetPixels(pixels);
        texture.filterMode = FilterMode.Bilinear;
        texture.Apply();
        return texture;
    }

    // Broken ring that spins around a pickup. The gaps are what make the rotation
    // readable - a solid ring would look static however fast it turned.
    private static Texture2D CreateDashedRingTexture(int size, int segments)
    {
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Color[] pixels = new Color[size * size];
        Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        float radius = size * 0.5f;
        float sample = 1f / SuperSamples;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int hits = 0;
                for (int sy = 0; sy < SuperSamples; sy++)
                {
                    for (int sx = 0; sx < SuperSamples; sx++)
                    {
                        Vector2 offset = new Vector2(x + (sx + 0.5f) * sample, y + (sy + 0.5f) * sample) - center;
                        float t = offset.magnitude / radius;
                        if (t < 0.74f || t > 0.96f)
                        {
                            continue;
                        }

                        float turn = Mathf.Repeat(Mathf.Atan2(offset.y, offset.x) / (Mathf.PI * 2f), 1f);
                        if (Mathf.Repeat(turn * segments, 1f) < 0.55f)
                        {
                            hits++;
                        }
                    }
                }

                float coverage = hits / (float)(SuperSamples * SuperSamples);
                pixels[y * size + x] = new Color(1f, 1f, 1f, coverage);
            }
        }

        texture.SetPixels(pixels);
        texture.filterMode = FilterMode.Bilinear;
        texture.Apply();
        return texture;
    }

    // One tile of parallax starfield. Stars are written with wrapped coordinates so
    // the tile is seamless top to bottom, which is what lets two copies scroll
    // forever without a visible join.
    private static Texture2D CreateStarTexture(int width, int height, int count, float maxRadius, float brightness)
    {
        Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        Color[] pixels = new Color[width * height];

        for (int i = 0; i < count; i++)
        {
            float centerX = Random.Range(0f, width);
            float centerY = Random.Range(0f, height);
            float radius = Random.Range(maxRadius * 0.45f, maxRadius);
            float intensity = brightness * Random.Range(0.45f, 1f);

            // A touch of colour variation keeps the field from looking like noise.
            Color tint = Random.value < 0.22f
                ? new Color(0.72f, 0.84f, 1f)
                : Random.value < 0.12f ? new Color(1f, 0.88f, 0.76f) : Color.white;

            int span = Mathf.CeilToInt(radius) + 1;
            for (int dy = -span; dy <= span; dy++)
            {
                for (int dx = -span; dx <= span; dx++)
                {
                    float distance = Mathf.Sqrt(dx * dx + dy * dy);
                    if (distance > radius)
                    {
                        continue;
                    }

                    float falloff = 1f - distance / radius;
                    float alpha = intensity * falloff * falloff;
                    int px = Mathf.FloorToInt(Mathf.Repeat(centerX + dx, width));
                    int py = Mathf.FloorToInt(Mathf.Repeat(centerY + dy, height));
                    int index = py * width + px;

                    Color existing = pixels[index];
                    pixels[index] = new Color(
                        Mathf.Max(existing.r, tint.r),
                        Mathf.Max(existing.g, tint.g),
                        Mathf.Max(existing.b, tint.b),
                        Mathf.Clamp01(existing.a + alpha));
                }
            }
        }

        texture.SetPixels(pixels);
        texture.filterMode = FilterMode.Bilinear;
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.Apply();
        return texture;
    }

    // A vertical bolt: straight sides, rounded caps, and a white-hot core down the
    // middle so the laser reads as a beam rather than a stretched pill.
    private static Texture2D CreateCapsuleTexture(Color color, int width, int height)
    {
        Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        float radius = width * 0.5f - 1f;
        float centerX = (width - 1) * 0.5f;
        float lowCap = radius + 1f;
        float highCap = height - 1f - radius;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float distanceX = Mathf.Abs(x - centerX);
                float distance = y < lowCap
                    ? Vector2.Distance(new Vector2(x, y), new Vector2(centerX, lowCap))
                    : y > highCap
                        ? Vector2.Distance(new Vector2(x, y), new Vector2(centerX, highCap))
                        : distanceX;

                if (distance > radius)
                {
                    texture.SetPixel(x, y, new Color(0f, 0f, 0f, 0f));
                    continue;
                }

                float core = 1f - Mathf.Clamp01(distanceX / radius);
                Color pixel = Color.Lerp(color, Color.white, core * core);
                texture.SetPixel(x, y, new Color(pixel.r, pixel.g, pixel.b, 1f));
            }
        }

        texture.filterMode = FilterMode.Bilinear;
        texture.Apply();
        return texture;
    }

    // Soft radial flare used for the flamethrower: hot in the middle, fading to a
    // transparent edge so overlapping shots blend into a continuous jet.
    private static Texture2D CreateSoftCircleTexture(Color inner, Color outer, int size, float falloff)
    {
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        float radius = size * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float t = Vector2.Distance(new Vector2(x, y), center) / radius;
                if (t >= 1f)
                {
                    texture.SetPixel(x, y, new Color(0f, 0f, 0f, 0f));
                    continue;
                }

                Color pixel = Color.Lerp(inner, outer, Mathf.Sqrt(t));
                texture.SetPixel(x, y, new Color(pixel.r, pixel.g, pixel.b, Mathf.Pow(1f - t, falloff)));
            }
        }

        texture.filterMode = FilterMode.Bilinear;
        texture.Apply();
        return texture;
    }

    // Haloed orb for plasma: a bright core wrapped in a separate glowing shell.
    private static Texture2D CreateRingTexture(Color core, Color halo, int size)
    {
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        float radius = size * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float t = Vector2.Distance(new Vector2(x, y), center) / radius;
                if (t >= 1f)
                {
                    texture.SetPixel(x, y, new Color(0f, 0f, 0f, 0f));
                    continue;
                }

                float shell = Mathf.Exp(-Mathf.Pow((t - 0.68f) / 0.20f, 2f));
                float middle = Mathf.Exp(-Mathf.Pow(t / 0.30f, 2f));
                float alpha = Mathf.Clamp01(shell + middle * 0.9f);
                Color pixel = Color.Lerp(halo, core, Mathf.Clamp01(middle));
                texture.SetPixel(x, y, new Color(pixel.r, pixel.g, pixel.b, alpha));
            }
        }

        texture.filterMode = FilterMode.Bilinear;
        texture.Apply();
        return texture;
    }

    private static Texture2D CreateRockTexture()
    {
        Texture2D texture = new Texture2D(64, 64, TextureFormat.RGBA32, false);
        Vector2 center = new Vector2(31.5f, 31.5f);
        float[] radii = { 23f, 26f, 20f, 25f, 22f, 27f, 20f, 24f, 22f, 25f, 21f, 26f };
        for (int y = 0; y < 64; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                Vector2 offset = new Vector2(x, y) - center;
                float angle = Mathf.Atan2(offset.y, offset.x);
                float segment = Mathf.Repeat(angle / (Mathf.PI * 2f), 1f) * radii.Length;
                int index = Mathf.FloorToInt(segment) % radii.Length;
                float radius = Mathf.Lerp(radii[index], radii[(index + 1) % radii.Length], segment - Mathf.Floor(segment));
                if (offset.magnitude <= radius)
                {
                    float shade = Mathf.Clamp01(0.48f + offset.y / 100f);
                    texture.SetPixel(x, y, new Color(shade * 0.8f, shade * 0.9f, shade, 1f));
                }
                else
                {
                    texture.SetPixel(x, y, new Color(0f, 0f, 0f, 0f));
                }
            }
        }

        texture.Apply();
        return texture;
    }

    // ---- Weapons -----------------------------------------------------------------

    private struct WeaponProfile
    {
        public string Name;
        public Sprite Sprite;
        public Texture2D Icon;
        public Color Tint;
        public float Speed;
        public float DamageMultiplier;
        public float FireIntervalMultiplier;
        public float Lifetime;
        public float Spread;
        public float Scale;
        public float HitRadius;
        public int Pierce;
    }

    private WeaponProfile GetWeaponProfile(WeaponType type)
    {
        switch (type)
        {
            case WeaponType.Laser:
                // Fast, thin and piercing: low damage per hit, but one bolt can punch
                // through a whole column of rocks.
                return new WeaponProfile
                {
                    Name = "LASER",
                    Sprite = laserSprite,
                    Icon = laserIcon,
                    Tint = new Color(0.65f, 1f, 0.72f),
                    Speed = 26f,
                    DamageMultiplier = 0.7f,
                    FireIntervalMultiplier = 0.85f,
                    Lifetime = 1.4f,
                    Spread = 4f,
                    Scale = 0.55f,
                    HitRadius = 0.06f,
                    Pierce = 2
                };

            case WeaponType.Flame:
                // A short-range jet. Heavy damage and a very high rate of fire, but the
                // shots die after a fraction of a second so you have to get close.
                return new WeaponProfile
                {
                    Name = "FLAME",
                    Sprite = flameSprite,
                    Icon = flameIcon,
                    Tint = new Color(1f, 0.52f, 0.18f),
                    Speed = 9f,
                    DamageMultiplier = 1f,
                    FireIntervalMultiplier = 0.7f,
                    Lifetime = 0.42f,
                    Spread = 14f,
                    Scale = 0.5f,
                    HitRadius = 0.18f,
                    Pierce = 0
                };

            case WeaponType.Plasma:
                // Slow, heavy single shots that bore through one target.
                return new WeaponProfile
                {
                    Name = "PLASMA",
                    Sprite = plasmaSprite,
                    Icon = plasmaIcon,
                    Tint = new Color(0.82f, 0.45f, 1f),
                    Speed = 11f,
                    DamageMultiplier = 2.4f,
                    FireIntervalMultiplier = 1.75f,
                    Lifetime = 1.8f,
                    Spread = 9f,
                    Scale = 0.42f,
                    HitRadius = 0.16f,
                    Pierce = 1
                };

            default:
                return new WeaponProfile
                {
                    Name = "BULLET",
                    Sprite = bulletSprite,
                    Icon = bulletIcon,
                    Tint = new Color(0.45f, 0.95f, 1f),
                    Speed = 14f,
                    DamageMultiplier = 1f,
                    FireIntervalMultiplier = 1f,
                    Lifetime = 2f,
                    Spread = 7f,
                    Scale = 0.16f,
                    HitRadius = 0.08f,
                    Pierce = 0
                };
        }
    }

    private struct ShipProfile
    {
        public Color Tint;
        public float Scale;
        public float SpeedBonusMin;
        public float SpeedBonusMax;
        public int Health;
        public int Score;
        public float DropChance;
    }

    // Bigger and cooler-coloured means tougher and slower. A pale red Scout dies to a
    // couple of hits; a gold Commander is twice the player's size and soaks a clip.
    private ShipProfile GetShipProfile(ShipTier tier)
    {
        switch (tier)
        {
            case ShipTier.Elite:
                return new ShipProfile
                {
                    Tint = new Color(1f, 0.62f, 0.22f),
                    Scale = 0.27f,
                    SpeedBonusMin = 1f,
                    SpeedBonusMax = 1.6f,
                    Health = 75,
                    Score = 35,
                    DropChance = 0.10f
                };

            case ShipTier.Master:
                return new ShipProfile
                {
                    Tint = new Color(0.78f, 0.45f, 1f),
                    Scale = 0.35f,
                    SpeedBonusMin = 0.7f,
                    SpeedBonusMax = 1.2f,
                    Health = 140,
                    Score = 80,
                    DropChance = 0.16f
                };

            case ShipTier.Commander:
                return new ShipProfile
                {
                    Tint = new Color(1f, 0.88f, 0.45f),
                    Scale = 0.45f,
                    SpeedBonusMin = 0.5f,
                    SpeedBonusMax = 1f,
                    Health = 230,
                    Score = 180,
                    DropChance = 0.30f
                };

            default:
                return new ShipProfile
                {
                    Tint = new Color(1f, 0.45f, 0.48f),
                    Scale = 0.2f,
                    SpeedBonusMin = 1.5f,
                    SpeedBonusMax = 2.2f,
                    Health = 35,
                    Score = 15,
                    DropChance = 0.06f
                };
        }
    }

    // Heavier tiers unlock with the level, so the roster escalates rather than
    // throwing a Commander at a level-one player.
    private ShipTier RollShipTier()
    {
        float roll = Random.value;
        if (level >= 3)
        {
            if (roll < 0.34f)
            {
                return ShipTier.Scout;
            }

            if (roll < 0.64f)
            {
                return ShipTier.Elite;
            }

            return roll < 0.88f ? ShipTier.Master : ShipTier.Commander;
        }

        if (level == 2)
        {
            if (roll < 0.52f)
            {
                return ShipTier.Scout;
            }

            return roll < 0.86f ? ShipTier.Elite : ShipTier.Master;
        }

        return roll < 0.82f ? ShipTier.Scout : ShipTier.Elite;
    }

    private float CurrentFireInterval(WeaponProfile profile)
    {
        float baseInterval = Mathf.Lerp(0.22f, 0.1f, (fireRateLevel - 1f) / (MaxStatLevel - 1f));
        return baseInterval * profile.FireIntervalMultiplier;
    }

    // Damage gains a flat level bonus on top of the pickup stat, so an unlucky player
    // tracks the 1x/1.85x/2.7x enemy toughness curve rather than falling off it, while
    // a maxed player gains proportionally less and is gently outpaced by level three.
    private int CurrentDamage(WeaponProfile profile)
    {
        float raw = (damageLevel + DamagePerLevel * (level - 1)) * profile.DamageMultiplier;

        // Split the volley: n streams share 1 + 0.3(n-1) times one stream's damage.
        float volleyTotal = 1f + ExtraStreamDamage * (multiShotLevel - 1);
        float perStream = volleyTotal / multiShotLevel;

        return Mathf.Max(1, Mathf.RoundToInt(raw * perStream * DamageScale));
    }

    private int ScaledShipHealth(int baseHealth)
    {
        return Mathf.Max(1, Mathf.RoundToInt(baseHealth * (1f + ToughnessPerLevel * (level - 1))));
    }

    // Closing speed rises on two counts: the world itself scrolls faster every level,
    // and hostiles get an explicit approach bonus on top of that.
    private float EnemyApproachSpeed(float tierBonusMin, float tierBonusMax)
    {
        return ScrollSpeed
            + ApproachSpeedPerLevel * (level - 1)
            + Random.Range(tierBonusMin, tierBonusMax);
    }

    private float BossBulletSpeed(float baseSpeed)
    {
        return baseSpeed * (1f + BossBulletSpeedPerLevel * (level - 1));
    }

    // ---- Game flow ---------------------------------------------------------------

    private void StartNewGame()
    {
        for (int i = 0; i < enemies.Count; i++)
        {
            if (enemies[i].Object != null)
            {
                Destroy(enemies[i].Object);
            }
        }

        for (int i = 0; i < shots.Count; i++)
        {
            if (shots[i].Object != null)
            {
                Destroy(shots[i].Object);
            }
        }

        for (int i = 0; i < pickups.Count; i++)
        {
            if (pickups[i].Object != null)
            {
                Destroy(pickups[i].Object);
            }
        }

        for (int i = 0; i < afterImages.Count; i++)
        {
            if (afterImages[i].Object != null)
            {
                Destroy(afterImages[i].Object);
            }
        }

        for (int i = 0; i < enemyShots.Count; i++)
        {
            if (enemyShots[i].Object != null)
            {
                Destroy(enemyShots[i].Object);
            }
        }

        DespawnBoss();

        enemies.Clear();
        shots.Clear();
        pickups.Clear();
        afterImages.Clear();
        enemyShots.Clear();

        if (player != null && scenePlayerShip == null)
        {
            Destroy(player.gameObject);
        }

        score = 0;
        lives = MaxLives;
        distanceTravelled = 0f;
        nextSpawnTime = Time.time + 1f;
        invulnerableUntil = 0f;
        gameOver = false;
        paused = false;
        level = 1;
        lastLevel = 1;
        levelMessageUntil = 0f;
        phase = GamePhase.Wave;
        phaseTimer = 0f;
        started = false;
        upgradeMessageUntil = 0f;
        upgradeMessage = string.Empty;
        nextPickupTime = Time.time + PickupFirstDelay;

        weaponType = WeaponType.Bullet;
        weaponExpiresAt = 0f;
        ultimateCharge = 0f;
        scheduledFireRateDrops = 0;
        fireRateLevel = 1;
        multiShotLevel = 1;
        damageLevel = 1;

        dashUntil = 0f;
        dashReadyAt = 0f;
        dashDirection = Vector2.up;

        // Put any half-finished damage flicker back before the renderers are re-read,
        // otherwise a death mid-flash would bake the red tint in as the new "normal".
        RestorePlayerColors();
        damageFlashUntil = 0f;

        if (scenePlayerShip != null)
        {
            player = scenePlayerShip;
            playerRenderers = player.GetComponentsInChildren<SpriteRenderer>();
        }
        else
        {
            GameObject playerObject = new GameObject("Player Ship");
            player = playerObject.transform;
            SpriteRenderer playerRenderer = playerObject.AddComponent<SpriteRenderer>();
            playerRenderer.sprite = playerSprite;
            playerRenderer.color = Color.white;
            FitSprite(playerObject.transform, playerSprite, 0.9f);
            playerRenderers = new SpriteRenderer[] { playerRenderer };
        }

        // The imported ship prefab authors its parts at sorting order 1, which would
        // let hostiles draw over the player. Lift every part above the playfield.
        for (int i = 0; i < playerRenderers.Length; i++)
        {
            if (playerRenderers[i] != null)
            {
                playerRenderers[i].sortingOrder = 20;
            }
        }

        playerOriginalColors = new Color[playerRenderers.Length];
        for (int i = 0; i < playerRenderers.Length; i++)
        {
            playerOriginalColors[i] = playerRenderers[i] != null ? playerRenderers[i].color : Color.white;
        }

        // Vertical shooters park the player low on the screen, facing up.
        player.rotation = Quaternion.identity;
        if (scenePlayerShip != null)
        {
            player.localScale = Vector3.one * 0.3f;
        }

        player.position = new Vector3(0f, -HalfHeight + 1.6f, 0f);

        for (int i = 0; i < backgroundLayers.Count; i++)
        {
            backgroundLayers[i].ResetPosition();
        }

        for (int i = 0; i < starLayers.Count; i++)
        {
            starLayers[i].ResetPosition();
        }

        gameCamera.transform.position = new Vector3(0f, 0f, -10f);
    }

    private static void FitSprite(Transform target, Sprite sprite, float maxSize)
    {
        float size = Mathf.Max(sprite.bounds.size.x, sprite.bounds.size.y);
        target.localScale = Vector3.one * (size > 0f ? maxSize / size : 1f);
    }

    private void Update()
    {
        if (Screen.width != lastScreenWidth || Screen.height != lastScreenHeight)
        {
            ApplyLetterboxViewport();
        }

        // Runs in every state so a flicker always finishes, even into a game over.
        UpdateDamageFlash();

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame && !gameOver)
        {
            paused = !paused;
        }

        if (gameOver || phase == GamePhase.Victory)
        {
            if ((keyboard != null && keyboard.enterKey.wasPressedThisFrame) ||
                (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame))
            {
                StartNewGame();
                started = true;
                nextSpawnTime = Time.time + 0.5f;
            }

            return;
        }

        if (!started)
        {
            if ((keyboard != null && (keyboard.enterKey.wasPressedThisFrame || keyboard.spaceKey.wasPressedThisFrame)) ||
                (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame))
            {
                started = true;
                nextSpawnTime = Time.time + 0.5f;
            }

            return;
        }

        if (paused)
        {
            return;
        }

        float deltaTime = Time.deltaTime;

        // Progress is measured by how far the world has scrolled, because the ship
        // itself no longer travels anywhere - the starfield comes to it.
        float scroll = ScrollSpeed * deltaTime;
        distanceTravelled += scroll;
        ScrollWorld(scroll);

        // Fire types are a loan, not a gift.
        if (weaponType != WeaponType.Bullet && Time.time >= weaponExpiresAt)
        {
            weaponType = WeaponType.Bullet;
            upgradeMessage = "FIRE TYPE EXPIRED  -  BULLET";
            upgradeMessageUntil = Time.time + 1.6f;
        }

        bool ultimatePressed = keyboard != null && keyboard.qKey.wasPressedThisFrame;
        ultimatePressed |= Gamepad.current != null && Gamepad.current.buttonNorth.wasPressedThisFrame;
        if (ultimatePressed)
        {
            FireUltimate();
        }

        UpdatePlayer(deltaTime, keyboard);
        UpdateAfterImages(deltaTime);
        UpdateShots(deltaTime);
        UpdateEnemies(deltaTime);
        UpdateEnemyShots(deltaTime);
        UpdatePickups(deltaTime);

        phaseTimer += deltaTime;
        switch (phase)
        {
            case GamePhase.Wave:
                UpdateWavePhase();
                break;
            case GamePhase.Intermission:
                UpdateIntermissionPhase();
                break;
            case GamePhase.Boss:
                UpdateBossPhase(deltaTime);
                break;
        }
    }

    private void UpdateWavePhase()
    {
        if (phaseTimer >= WaveDuration)
        {
            phase = GamePhase.Intermission;
            phaseTimer = 0f;
            return;
        }

        if (Time.time >= nextSpawnTime)
        {
            for (int i = 0; i < level; i++)
            {
                SpawnEnemy();
            }

            nextSpawnTime = Time.time + Mathf.Max(0.6f, 1.6f - level * 0.25f);
        }

        // The two mandated fire-rate drops ignore the usual spacing rules entirely.
        if (scheduledFireRateDrops < FireRateDropTimes.Length &&
            phaseTimer >= FireRateDropTimes[scheduledFireRateDrops])
        {
            scheduledFireRateDrops++;

            // Substitute damage once fire rate is capped, so a mandated drop is never
            // a wasted one.
            SpawnPickupAt(
                new Vector2(
                    Random.Range(-HalfWidth + PlayfieldMargin, HalfWidth - PlayfieldMargin),
                    HalfHeight + SpawnMargin),
                fireRateLevel < MaxStatLevel ? PickupKind.FireRate : PickupKind.Damage);
        }

        if (Time.time >= nextPickupTime && pickups.Count < 2)
        {
            SpawnPickup();
            nextPickupTime = Time.time + PickupTimerInterval;
        }
    }

    // Three seconds of quiet: nothing new spawns, the stragglers fall away, and the
    // warning banner names what is coming.
    private void UpdateIntermissionPhase()
    {
        if (phaseTimer >= IntermissionDuration)
        {
            phase = GamePhase.Boss;
            phaseTimer = 0f;
            SpawnBoss();
        }
    }

    private void UpdateBossPhase(float deltaTime)
    {
        UpdateBoss(deltaTime);
        if (bossObject != null)
        {
            return;
        }

        if (level < MaxLevel)
        {
            level++;
            lastLevel = level;
            levelMessageUntil = Time.time + 2f;
            phase = GamePhase.Wave;
            phaseTimer = 0f;
            scheduledFireRateDrops = 0;
            nextSpawnTime = Time.time + 2f;
            nextPickupTime = Mathf.Min(nextPickupTime, Time.time + 8f);
            return;
        }

        phase = GamePhase.Victory;
    }

    private void RestorePlayerColors()
    {
        if (playerRenderers == null || playerOriginalColors == null ||
            playerOriginalColors.Length != playerRenderers.Length)
        {
            return;
        }

        for (int i = 0; i < playerRenderers.Length; i++)
        {
            if (playerRenderers[i] != null)
            {
                playerRenderers[i].color = playerOriginalColors[i];
            }
        }
    }

    // Every part of the hull strobes red for the length of the invulnerability window,
    // which doubles as the tell for how long you are still safe.
    private void UpdateDamageFlash()
    {
        if (damageFlashUntil <= 0f)
        {
            return;
        }

        if (Time.time >= damageFlashUntil || playerRenderers == null || playerOriginalColors == null ||
            playerOriginalColors.Length != playerRenderers.Length)
        {
            RestorePlayerColors();
            damageFlashUntil = 0f;
            return;
        }

        bool red = Mathf.Repeat((damageFlashUntil - Time.time) * DamageFlashRate, 1f) < 0.5f;
        for (int i = 0; i < playerRenderers.Length; i++)
        {
            SpriteRenderer renderer = playerRenderers[i];
            if (renderer == null)
            {
                continue;
            }

            Color original = playerOriginalColors[i];
            renderer.color = red
                ? new Color(1f, 0.16f, 0.16f, original.a)
                : original;
        }
    }

    private void ScrollWorld(float distance)
    {
        // Wrap a layer only once it is far enough below the view that neither the
        // nebula itself nor the debris parented to it can pop in front of the camera.
        float wrapBelow = -(HalfHeight + 26f);
        for (int i = 0; i < backgroundLayers.Count; i++)
        {
            backgroundLayers[i].Scroll(distance, wrapBelow, backgroundLoopDistance);
        }

        for (int i = 0; i < starLayers.Count; i++)
        {
            starLayers[i].Scroll(distance);
        }
    }

    private void UpdatePlayer(float deltaTime, Keyboard keyboard)
    {
        Vector2 movement = Vector2.zero;
        if (keyboard != null)
        {
            movement.x = (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed ? 1f : 0f)
                - (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed ? 1f : 0f);
            movement.y = (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed ? 1f : 0f)
                - (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed ? 1f : 0f);
        }

        Gamepad gamepad = Gamepad.current;
        if (gamepad != null && gamepad.leftStick.ReadValue().sqrMagnitude > 0.05f)
        {
            movement = gamepad.leftStick.ReadValue();
        }

        if (movement.sqrMagnitude > 1f)
        {
            movement.Normalize();
        }

        TryStartDash(keyboard, gamepad, movement);

        // A dash overrides steering for its duration: a committed burst in the
        // direction it was launched, not a steerable speed boost.
        Vector2 velocity = IsDashing ? dashDirection * DashSpeed : movement * PlayerSpeed;

        Vector2 position = (Vector2)player.position + velocity * deltaTime;
        position.x = Mathf.Clamp(position.x, -HalfWidth + PlayfieldMargin, HalfWidth - PlayfieldMargin);
        position.y = Mathf.Clamp(position.y, -HalfHeight + PlayfieldMargin, HalfHeight - PlayfieldMargin);
        player.position = position;
        player.rotation = Quaternion.identity;

        if (IsDashing && Time.time >= nextTrailTime)
        {
            SpawnAfterImage();
            nextTrailTime = Time.time + DashTrailInterval;
        }

        bool firing = Mouse.current != null && Mouse.current.leftButton.isPressed;
        firing |= keyboard != null && keyboard.spaceKey.isPressed;
        firing |= gamepad != null && gamepad.rightTrigger.isPressed;
        if (firing && Time.time >= nextShotTime)
        {
            WeaponProfile profile = GetWeaponProfile(weaponType);
            FireWeapon(profile);
            nextShotTime = Time.time + CurrentFireInterval(profile);
        }
    }

    // Dashing costs nothing but the cooldown, and grants invulnerability for the
    // burst, so it is a dodge: the answer to a rock already filling your lane.
    private void TryStartDash(Keyboard keyboard, Gamepad gamepad, Vector2 movement)
    {
        if (IsDashing || Time.time < dashReadyAt || movement.sqrMagnitude < 0.01f)
        {
            return;
        }

        bool dashPressed = keyboard != null &&
            (keyboard.leftShiftKey.wasPressedThisFrame || keyboard.rightShiftKey.wasPressedThisFrame);
        dashPressed |= Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;
        dashPressed |= gamepad != null &&
            (gamepad.buttonSouth.wasPressedThisFrame || gamepad.leftShoulder.wasPressedThisFrame);

        if (!dashPressed)
        {
            return;
        }

        dashDirection = movement.normalized;
        dashUntil = Time.time + DashDuration;
        dashReadyAt = Time.time + DashCooldown;
        nextTrailTime = 0f;
        invulnerableUntil = Mathf.Max(invulnerableUntil, dashUntil + DashInvulnerabilityGrace);
    }

    private void SpawnAfterImage()
    {
        if (playerSprite == null)
        {
            return;
        }

        GameObject imageObject = new GameObject("Dash Trail");
        imageObject.transform.position = GetPlayerSpriteCenter();
        imageObject.transform.rotation = player.rotation;
        imageObject.transform.localScale = player.localScale;
        SpriteRenderer renderer = imageObject.AddComponent<SpriteRenderer>();
        renderer.sprite = playerSprite;
        renderer.sortingOrder = 18;
        renderer.color = new Color(0.5f, 0.85f, 1f, 0.5f);
        float scale = player.localScale.x;
        afterImages.Add(new AfterImage(imageObject, renderer, 0.22f, scale, scale, 0.5f));
    }

    private void UpdateAfterImages(float deltaTime)
    {
        for (int i = afterImages.Count - 1; i >= 0; i--)
        {
            AfterImage image = afterImages[i];
            image.Life -= deltaTime;
            if (image.Life <= 0f)
            {
                Destroy(image.Object);
                afterImages.RemoveAt(i);
                continue;
            }

            float t = 1f - image.Life / image.TotalLife;
            image.Object.transform.localScale =
                Vector3.one * Mathf.Lerp(image.StartScale, image.EndScale, t);
            Color color = image.Renderer.color;
            image.Renderer.color = new Color(color.r, color.g, color.b, image.StartAlpha * (1f - t));
        }
    }

    private Vector2 GetPlayerSpriteCenter()
    {
        if (playerRenderers == null || playerRenderers.Length == 0)
        {
            return player.position;
        }

        bool hasBounds = false;
        Bounds combinedBounds = new Bounds(player.position, Vector3.zero);
        for (int i = 0; i < playerRenderers.Length; i++)
        {
            SpriteRenderer renderer = playerRenderers[i];
            if (renderer == null || !renderer.enabled || renderer.sprite == null)
            {
                continue;
            }

            if (!hasBounds)
            {
                combinedBounds = renderer.bounds;
                hasBounds = true;
            }
            else
            {
                combinedBounds.Encapsulate(renderer.bounds);
            }
        }

        return hasBounds ? combinedBounds.center : (Vector2)player.position;
    }

    private void FireShot(WeaponProfile profile, Vector2 direction)
    {
        if (direction.sqrMagnitude < 0.01f)
        {
            direction = Vector2.up;
        }

        direction.Normalize();
        GameObject shotObject = new GameObject("Player Shot");
        shotObject.transform.position = GetPlayerSpriteCenter();
        shotObject.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90f);
        shotObject.transform.localScale = Vector3.one * profile.Scale;
        SpriteRenderer renderer = shotObject.AddComponent<SpriteRenderer>();
        renderer.sprite = profile.Sprite;
        renderer.color = Color.white;
        renderer.sortingOrder = 21;
        shots.Add(new Shot(
            shotObject,
            direction * profile.Speed,
            profile.Lifetime,
            CurrentDamage(profile),
            profile.HitRadius,
            profile.Pierce));
    }

    // Shots always travel up the screen; the multi-shot stat widens the fan and the
    // weapon decides how tight that fan is.
    private void FireWeapon(WeaponProfile profile)
    {
        int shotCount = multiShotLevel;
        for (int i = 0; i < shotCount; i++)
        {
            float angleOffset = shotCount == 1 ? 0f : (i - (shotCount - 1) * 0.5f) * profile.Spread;
            Vector2 shotDirection = Quaternion.Euler(0f, 0f, angleOffset) * Vector2.up;
            FireShot(profile, shotDirection);
        }
    }

    // ---- Enemies -----------------------------------------------------------------

    // Enemies enter above the top edge. Some are dropped directly into the player's
    // column so they bear straight down on the ship; the rest spread across the lane.
    private Vector2 GetSpawnPoint()
    {
        float minX = -HalfWidth + PlayfieldMargin;
        float maxX = HalfWidth - PlayfieldMargin;
        float x = Random.value < 0.45f
            ? player.position.x + Random.Range(-0.35f, 0.35f)
            : Random.Range(minX, maxX);
        return new Vector2(Mathf.Clamp(x, minX, maxX), HalfHeight + SpawnMargin);
    }

    private void SpawnEnemy()
    {
        Vector2 spawn = GetSpawnPoint();
        if (Random.value < 0.15f + level * 0.1f)
        {
            SpawnEnemyShip(spawn);
            return;
        }

        SpawnRock(spawn);
    }

    private void SpawnRock(Vector2 spawn)
    {
        GameObject enemyObject = new GameObject("Hostile Asteroid");
        enemyObject.transform.position = spawn;
        enemyObject.transform.localScale = Vector3.one * Random.Range(0.75f, 1.25f);
        SpriteRenderer renderer = enemyObject.AddComponent<SpriteRenderer>();
        renderer.sprite = asteroidSprites.Count > 0
            ? asteroidSprites[Random.Range(0, asteroidSprites.Count)]
            : asteroidSprite;
        renderer.color = new Color(1f, Random.Range(0.45f, 0.72f), Random.Range(0.38f, 0.55f));
        renderer.sortingOrder = 10;

        // Straight down, constant velocity - no homing and no sideways drift.
        float speed = EnemyApproachSpeed(0.4f, 1.2f);
        float radius = Mathf.Max(renderer.bounds.extents.x, renderer.bounds.extents.y);
        int health = level >= 2 ? 30 : 15;
        enemies.Add(new Enemy(enemyObject, Vector2.down * speed, radius, health, renderer, 10, PickupDropChance));
    }

    private void SpawnEnemyShip(Vector2 spawn)
    {
        // Interceptors face down the screen and dive straight at the player, same as
        // the rocks - the tier decides how big, how fast and how tough.
        Quaternion facingDown = Quaternion.Euler(0f, 0f, 180f);
        ShipProfile ship = GetShipProfile(RollShipTier());
        float speed = EnemyApproachSpeed(ship.SpeedBonusMin, ship.SpeedBonusMax);
        int health = ScaledShipHealth(ship.Health);

        if (scenePlayerShip == null)
        {
            GameObject fallbackObject = new GameObject("Hostile Interceptor");
            fallbackObject.transform.position = spawn;
            fallbackObject.transform.rotation = facingDown;
            SpriteRenderer fallbackRenderer = fallbackObject.AddComponent<SpriteRenderer>();
            fallbackRenderer.sprite = playerSprite;
            fallbackRenderer.color = ship.Tint;
            fallbackRenderer.sortingOrder = 10;
            FitSprite(fallbackObject.transform, playerSprite, ship.Scale * 3.3f);
            float fallbackRadius = Mathf.Max(fallbackRenderer.bounds.extents.x, fallbackRenderer.bounds.extents.y);
            enemies.Add(new Enemy(fallbackObject, Vector2.down * speed, fallbackRadius, health, fallbackRenderer,
                ship.Score, ship.DropChance, isShip: true));
            return;
        }

        GameObject enemyObject = Instantiate(scenePlayerShip.gameObject, spawn, facingDown);
        enemyObject.name = "Hostile Interceptor";
        enemyObject.transform.localScale = Vector3.one * ship.Scale;

        SpriteRenderer mainRenderer = null;
        Bounds bounds = new Bounds(spawn, Vector3.zero);
        bool hasBounds = false;
        SpriteRenderer[] renderers = enemyObject.GetComponentsInChildren<SpriteRenderer>();
        for (int i = 0; i < renderers.Length; i++)
        {
            SpriteRenderer renderer = renderers[i];
            if (!renderer.enabled || renderer.sprite == null)
            {
                continue;
            }

            renderer.color = new Color(ship.Tint.r, ship.Tint.g, ship.Tint.b, renderer.color.a);
            renderer.sortingOrder = 10;
            if (!hasBounds)
            {
                bounds = renderer.bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }

            if (mainRenderer == null ||
                renderer.bounds.size.sqrMagnitude > mainRenderer.bounds.size.sqrMagnitude)
            {
                mainRenderer = renderer;
            }
        }

        if (mainRenderer == null)
        {
            Destroy(enemyObject);
            return;
        }

        float radius = Mathf.Max(bounds.extents.x, bounds.extents.y);
        enemies.Add(new Enemy(enemyObject, Vector2.down * speed, radius, health, mainRenderer,
            ship.Score, ship.DropChance, isShip: true));
    }

    private void UpdateShots(float deltaTime)
    {
        float topEdge = HalfHeight + 1f;
        for (int i = shots.Count - 1; i >= 0; i--)
        {
            Shot shot = shots[i];
            shot.Lifetime -= deltaTime;
            shot.Object.transform.position += (Vector3)(shot.Velocity * deltaTime);

            bool spent = false;
            if (bossObject != null && !shot.HitBoss && Time.time >= bossEntryUntil)
            {
                float bossReach = bossRadius + shot.HitRadius;
                if (((Vector2)bossTransform.position - (Vector2)shot.Object.transform.position).sqrMagnitude
                    <= bossReach * bossReach)
                {
                    shot.HitBoss = true;
                    DamageBoss(shot.Damage);
                    if (shot.Pierce <= 0)
                    {
                        spent = true;
                    }
                    else
                    {
                        shot.Pierce--;
                    }
                }
            }

            for (int j = enemies.Count - 1; j >= 0 && !spent; j--)
            {
                Enemy enemy = enemies[j];
                // A piercing shot must not re-hit something it has already passed
                // through, so each shot remembers its victims.
                if (shot.HasHit(enemy))
                {
                    continue;
                }

                float reach = enemy.Radius + shot.HitRadius;
                if (((Vector2)enemy.Object.transform.position - (Vector2)shot.Object.transform.position).sqrMagnitude
                    > reach * reach)
                {
                    continue;
                }

                enemy.Health -= shot.Damage;
                shot.MarkHit(enemy);

                if (enemy.Health <= 0)
                {
                    Vector2 enemyPosition = enemy.Object.transform.position;
                    Destroy(enemy.Object);
                    enemies.RemoveAt(j);
                    score += enemy.ScoreValue;
                    ultimateCharge = Mathf.Min(1f, ultimateCharge +
                        Mathf.Min(UltimateChargeCap, enemy.ScoreValue * UltimateChargePerScore));
                    if (Random.value < enemy.DropChance && pickups.Count == 0)
                    {
                        SpawnPickupAt(enemyPosition, RollPickupKind());
                    }
                }
                else
                {
                    // Hold the flash for a moment so a non-fatal hit actually reads.
                    enemy.Renderer.color = new Color(1f, 0.85f, 0.7f);
                    enemy.FlashUntil = Time.time + 0.08f;
                }

                if (shot.Pierce <= 0)
                {
                    spent = true;
                    break;
                }

                shot.Pierce--;
            }

            if (spent || shot.Lifetime <= 0f || shot.Object.transform.position.y > topEdge)
            {
                Destroy(shot.Object);
                shots.RemoveAt(i);
            }
        }
    }

    // ---- Pickups -----------------------------------------------------------------

    // Only offer upgrades that can still do something. If every stat is capped the
    // roll falls back to a weapon swap, which is always meaningful.
    private PickupKind RollPickupKind()
    {
        // Fire rate is not in this pool at all - it arrives on the schedule above.
        // Weapons are common because they expire, the multiplier is the rare prize.
        List<PickupKind> candidates = new List<PickupKind>();
        for (int i = 0; i < 8; i++)
        {
            candidates.Add(PickupKind.Weapon);
        }

        for (int i = 0; i < 4; i++)
        {
            if (damageLevel < MaxStatLevel)
            {
                candidates.Add(PickupKind.Damage);
            }
        }

        if (multiShotLevel < MaxStatLevel)
        {
            candidates.Add(PickupKind.MultiShot);
        }

        // Repairs only enter the pool when there is damage to undo, and the full
        // restore waits until you are one hit from losing the ship - so neither can
        // be wasted on a player already at full hull.
        if (lives < MaxLives)
        {
            for (int i = 0; i < 4; i++)
            {
                candidates.Add(PickupKind.Repair);
            }
        }

        if (lives <= 1)
        {
            for (int i = 0; i < 3; i++)
            {
                candidates.Add(PickupKind.FullRepair);
            }
        }

        return candidates[Random.Range(0, candidates.Count)];
    }

    private WeaponType RollDifferentWeapon()
    {
        // BULLET is the fallback you revert to, never something a pickup grants.
        WeaponType[] all = { WeaponType.Laser, WeaponType.Flame, WeaponType.Plasma };
        WeaponType choice = weaponType;
        for (int guard = 0; guard < 16 && choice == weaponType; guard++)
        {
            choice = all[Random.Range(0, all.Length)];
        }

        return choice;
    }

    private void SpawnPickup()
    {
        float minX = -HalfWidth + PlayfieldMargin;
        float maxX = HalfWidth - PlayfieldMargin;
        SpawnPickupAt(new Vector2(Random.Range(minX, maxX), HalfHeight + SpawnMargin), RollPickupKind());
    }

    private void SpawnPickupAt(Vector2 position, PickupKind kind)
    {
        WeaponType granted = kind == PickupKind.Weapon ? RollDifferentWeapon() : weaponType;

        Sprite sprite;
        Color tint;
        switch (kind)
        {
            case PickupKind.FireRate:
                sprite = ratePickupSprite;
                tint = new Color(0.4f, 0.95f, 1f);
                break;
            case PickupKind.MultiShot:
                sprite = multiPickupSprite;
                tint = new Color(1f, 0.8f, 0.22f);
                break;
            case PickupKind.Damage:
                sprite = damagePickupSprite;
                tint = new Color(1f, 0.42f, 0.32f);
                break;
            case PickupKind.Repair:
                sprite = repairPickupSprite;
                tint = new Color(0.4f, 1f, 0.55f);
                break;
            case PickupKind.FullRepair:
                sprite = fullRepairPickupSprite;
                tint = new Color(1f, 0.95f, 0.6f);
                break;
            default:
                sprite = weaponPickupSprite;
                tint = GetWeaponProfile(granted).Tint;
                break;
        }

        // The full restore is drawn larger as well as differently shaped, so it reads
        // as the bigger prize from across the screen.
        float size = kind == PickupKind.FullRepair ? 0.8f : 0.6f;

        GameObject pickupObject = new GameObject("Upgrade - " + kind);
        pickupObject.transform.position = position;

        // Three parts: a soft halo that does the actual work of catching the eye, a
        // broken ring that spins the other way so the thing reads as alive, and the
        // icon that says which upgrade it is.
        GameObject haloObject = new GameObject("Halo");
        haloObject.transform.SetParent(pickupObject.transform, false);
        haloObject.transform.localScale = Vector3.one * size * 3.1f;
        SpriteRenderer haloRenderer = haloObject.AddComponent<SpriteRenderer>();
        haloRenderer.sprite = glowSprite;
        haloRenderer.color = new Color(tint.r, tint.g, tint.b, 0.45f);
        haloRenderer.sortingOrder = 16;

        GameObject ringObject = new GameObject("Ring");
        ringObject.transform.SetParent(pickupObject.transform, false);
        ringObject.transform.localScale = Vector3.one * size * 1.7f;
        SpriteRenderer ringRenderer = ringObject.AddComponent<SpriteRenderer>();
        ringRenderer.sprite = dashedRingSprite;
        ringRenderer.color = new Color(tint.r, tint.g, tint.b, 0.8f);
        ringRenderer.sortingOrder = 17;

        GameObject iconObject = new GameObject("Icon");
        iconObject.transform.SetParent(pickupObject.transform, false);
        iconObject.transform.localScale = Vector3.one * size;
        SpriteRenderer iconRenderer = iconObject.AddComponent<SpriteRenderer>();
        iconRenderer.sprite = sprite;
        iconRenderer.color = tint;
        iconRenderer.sortingOrder = 19;

        // Pickups ride the scroll so they stay part of the world rather than hanging
        // motionless while everything else slides past.
        Pickup spawned = new Pickup(pickupObject, Vector2.down * ScrollSpeed, kind, granted)
        {
            Halo = haloObject.transform,
            HaloRenderer = haloRenderer,
            Ring = ringObject.transform,
            Icon = iconObject.transform,
            IconRenderer = iconRenderer,
            Tint = tint,
            Size = size,
            Seed = Random.Range(0f, 6f)
        };
        pickups.Add(spawned);

        // A lucky kill drop also pushes the timed fallback back, so the two sources
        // cannot stack into a burst of upgrades.
        nextPickupTime = Mathf.Max(nextPickupTime, Time.time + PickupTimerAfterPickup);
    }

    private void CollectPickup(Pickup pickup)
    {
        switch (pickup.Kind)
        {
            case PickupKind.FireRate:
                fireRateLevel = Mathf.Min(MaxStatLevel, fireRateLevel + 1);
                upgradeMessage = "FIRE RATE UP  -  LEVEL " + fireRateLevel;
                break;
            case PickupKind.MultiShot:
                multiShotLevel = Mathf.Min(MaxStatLevel, multiShotLevel + 1);
                upgradeMessage = "MULTI-SHOT UP  -  " + multiShotLevel + " STREAMS";
                break;
            case PickupKind.Damage:
                damageLevel = Mathf.Min(MaxStatLevel, damageLevel + 1);
                upgradeMessage = "DAMAGE UP  -  LEVEL " + damageLevel;
                break;
            case PickupKind.Repair:
                lives = Mathf.Min(MaxLives, lives + 1);
                upgradeMessage = "HULL REPAIRED  -  " + lives + " / " + MaxLives;
                break;
            case PickupKind.FullRepair:
                lives = MaxLives;
                upgradeMessage = "HULL FULLY RESTORED";
                break;
            default:
                weaponType = pickup.GrantedWeapon;
                weaponExpiresAt = Time.time + WeaponDuration;
                upgradeMessage = GetWeaponProfile(weaponType).Name + "  -  " + (int)WeaponDuration + "s";
                break;
        }

        score += 25;
        upgradeMessageUntil = Time.time + 2.4f;
        nextPickupTime = Time.time + PickupTimerAfterPickup;
    }

    private void UpdatePickups(float deltaTime)
    {
        Vector2 playerPosition = player.position;
        float bottomEdge = -(HalfHeight + SpawnMargin);
        for (int i = pickups.Count - 1; i >= 0; i--)
        {
            Pickup pickup = pickups[i];
            pickup.Lifetime -= deltaTime;
            pickup.Object.transform.position += (Vector3)(pickup.Velocity * deltaTime);

            // Breathing halo, counter-rotating ring, slowly spinning icon. Three cheap
            // motions that together make a pickup impossible to lose in the starfield.
            float pulse = Mathf.Sin((Time.time + pickup.Seed) * 5.2f);
            if (pickup.Icon != null)
            {
                pickup.Icon.Rotate(0f, 0f, 65f * deltaTime);
            }

            if (pickup.Ring != null)
            {
                pickup.Ring.Rotate(0f, 0f, -115f * deltaTime);
            }

            if (pickup.Halo != null && pickup.HaloRenderer != null)
            {
                pickup.Halo.localScale = Vector3.one * (pickup.Size * 3.1f * (1f + pulse * 0.13f));
                pickup.HaloRenderer.color = new Color(
                    pickup.Tint.r, pickup.Tint.g, pickup.Tint.b, 0.42f + pulse * 0.22f);
            }

            if (pickup.IconRenderer != null)
            {
                pickup.IconRenderer.color = Color.Lerp(pickup.Tint, Color.white, 0.25f + pulse * 0.25f);
            }
            Vector2 pickupPosition = pickup.Object.transform.position;
            if ((pickupPosition - playerPosition).sqrMagnitude <= 0.75f * 0.75f)
            {
                CollectPickup(pickup);
                Destroy(pickup.Object);
                pickups.RemoveAt(i);
            }
            else if (pickup.Lifetime <= 0f || pickupPosition.y < bottomEdge)
            {
                Destroy(pickup.Object);
                pickups.RemoveAt(i);
            }
        }
    }

    private void UpdateEnemies(float deltaTime)
    {
        float bottomEdge = -(HalfHeight + SpawnMargin);
        for (int i = enemies.Count - 1; i >= 0; i--)
        {
            Enemy enemy = enemies[i];
            enemy.Object.transform.position += (Vector3)(enemy.Velocity * deltaTime);

            if (enemy.FlashUntil > 0f && Time.time >= enemy.FlashUntil)
            {
                enemy.Renderer.color = enemy.OriginalColor;
                enemy.FlashUntil = 0f;
            }

            // Rocks tumble as they fall; their path stays dead straight regardless.
            if (!enemy.IsShip)
            {
                enemy.Object.transform.Rotate(0f, 0f, 35f * deltaTime);
            }

            Vector2 difference = (Vector2)enemy.Object.transform.position - (Vector2)player.position;
            if (difference.sqrMagnitude <= (enemy.Radius + PlayerHitRadius) * (enemy.Radius + PlayerHitRadius) &&
                Time.time >= invulnerableUntil)
            {
                Destroy(enemy.Object);
                enemies.RemoveAt(i);
                DamagePlayer();
                continue;
            }

            if (enemy.Object.transform.position.y < bottomEdge)
            {
                Destroy(enemy.Object);
                enemies.RemoveAt(i);
            }
        }
    }

    // ---- Boss --------------------------------------------------------------------

    private struct BossProfile
    {
        public string Name;
        public string Title;
        public Color Tint;
        public Color BulletTint;
        public float Scale;
        public int Health;
        public int Score;
        public BossPattern[] Patterns;
    }

    // Each boss adds patterns rather than replacing them, so the fights read as an
    // escalation of the same vocabulary instead of three unrelated encounters.
    private BossProfile GetBossProfile(int bossLevel)
    {
        switch (bossLevel)
        {
            case 2:
                return new BossProfile
                {
                    Name = "NOCTIVAR",
                    Title = "THE VOID SOVEREIGN",
                    Tint = new Color(0.76f, 0.44f, 1f),
                    BulletTint = new Color(0.87f, 0.62f, 1f),
                    Scale = 1.05f,
                    Health = 6000,
                    Score = 2500,
                    Patterns = new[]
                    {
                        BossPattern.AimedBurst, BossPattern.Ring, BossPattern.WallGap,
                        BossPattern.Spiral, BossPattern.Summon
                    }
                };

            case 3:
                return new BossProfile
                {
                    Name = "THANATOS PRIME",
                    Title = "END OF THE LINE",
                    Tint = new Color(1f, 0.84f, 0.4f),
                    BulletTint = new Color(1f, 0.72f, 0.38f),
                    Scale = 1.3f,
                    Health = 12000,
                    Score = 6000,
                    Patterns = new[]
                    {
                        BossPattern.Spiral, BossPattern.Ring, BossPattern.AimedBurst,
                        BossPattern.WallGap, BossPattern.Charge, BossPattern.Summon
                    }
                };

            default:
                return new BossProfile
                {
                    Name = "CERBERAX",
                    Title = "THE GATE WARDEN",
                    Tint = new Color(1f, 0.42f, 0.46f),
                    BulletTint = new Color(1f, 0.58f, 0.5f),
                    Scale = 0.9f,
                    Health = 1800,
                    Score = 1200,
                    Patterns = new[] { BossPattern.AimedBurst, BossPattern.WallGap, BossPattern.Summon }
                };
        }
    }

    private void SpawnBoss()
    {
        BossProfile profile = GetBossProfile(level);
        bossName = profile.Name;
        bossMaxHealth = profile.Health;
        bossHealth = profile.Health;
        bossScore = profile.Score;
        bossPatterns = profile.Patterns;
        bossBulletTint = profile.BulletTint;
        bossPattern = profile.Patterns[0];
        bossSpiralAngle = 0f;
        bossSwayPhase = 0f;
        bossFlashUntil = 0f;

        Vector2 entry = new Vector2(0f, HalfHeight + 4f);
        Quaternion facingDown = Quaternion.Euler(0f, 0f, 180f);

        if (scenePlayerShip != null)
        {
            bossObject = Instantiate(scenePlayerShip.gameObject, entry, facingDown);
        }
        else
        {
            bossObject = new GameObject("Boss");
            bossObject.transform.SetPositionAndRotation(entry, facingDown);
            SpriteRenderer fallbackRenderer = bossObject.AddComponent<SpriteRenderer>();
            fallbackRenderer.sprite = playerSprite;
            FitSprite(bossObject.transform, playerSprite, 1f);
        }

        bossObject.name = "Boss - " + profile.Name;
        bossTransform = bossObject.transform;
        bossTransform.localScale = Vector3.one * profile.Scale;

        bossRenderers = bossObject.GetComponentsInChildren<SpriteRenderer>();
        bossOriginalColors = new Color[bossRenderers.Length];
        Bounds bounds = new Bounds(entry, Vector3.zero);
        bool hasBounds = false;
        for (int i = 0; i < bossRenderers.Length; i++)
        {
            SpriteRenderer renderer = bossRenderers[i];
            renderer.color = new Color(profile.Tint.r, profile.Tint.g, profile.Tint.b, renderer.color.a);
            renderer.sortingOrder = 12;
            bossOriginalColors[i] = renderer.color;

            if (!renderer.enabled || renderer.sprite == null)
            {
                continue;
            }

            if (!hasBounds)
            {
                bounds = renderer.bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        // The sprite bounds include a lot of empty corner, so the body hitbox is
        // pulled in to roughly the visible hull.
        bossRadius = hasBounds ? Mathf.Max(bounds.extents.x, bounds.extents.y) * 0.72f : 1.2f;

        bossEntryUntil = Time.time + BossEntryDuration;
        bossPatternUntil = bossEntryUntil;
        bossNextAction = bossEntryUntil + 0.6f;
    }

    private void DespawnBoss()
    {
        if (bossObject != null)
        {
            Destroy(bossObject);
        }

        bossObject = null;
        bossTransform = null;
        bossRenderers = null;
        bossOriginalColors = null;
    }

    // Aggression rises as the boss loses health: every cadence is divided by it, so a
    // cornered boss fires noticeably faster and throws denser rings.
    private float BossAggression()
    {
        float lost = bossMaxHealth > 0 ? 1f - (float)bossHealth / bossMaxHealth : 0f;
        return 1f + lost * 0.9f;
    }

    private void DamageBoss(int damage)
    {
        bossHealth -= damage;
        if (bossHealth <= 0)
        {
            DefeatBoss();
            return;
        }

        if (bossRenderers == null)
        {
            return;
        }

        for (int i = 0; i < bossRenderers.Length; i++)
        {
            if (bossRenderers[i] != null)
            {
                bossRenderers[i].color = new Color(1f, 0.92f, 0.86f, bossOriginalColors[i].a);
            }
        }

        bossFlashUntil = Time.time + 0.05f;
    }

    private void RestoreBossColors()
    {
        if (bossRenderers == null || bossOriginalColors == null ||
            bossOriginalColors.Length != bossRenderers.Length)
        {
            return;
        }

        for (int i = 0; i < bossRenderers.Length; i++)
        {
            if (bossRenderers[i] != null)
            {
                bossRenderers[i].color = bossOriginalColors[i];
            }
        }
    }

    private void DefeatBoss()
    {
        score += bossScore;
        upgradeMessage = bossName + " DESTROYED";
        upgradeMessageUntil = Time.time + 2.5f;

        // Clearing the screen on a kill is the genre convention, and it stops a stray
        // bullet from killing the player during the victory beat.
        for (int i = 0; i < enemyShots.Count; i++)
        {
            if (enemyShots[i].Object != null)
            {
                Destroy(enemyShots[i].Object);
            }
        }

        enemyShots.Clear();
        DespawnBoss();
    }

    private void UpdateBoss(float deltaTime)
    {
        if (bossObject == null)
        {
            return;
        }

        bossSwayPhase += deltaTime;
        float hoverY = HalfHeight * 0.52f;

        if (Time.time < bossEntryUntil)
        {
            float entered = 1f - (bossEntryUntil - Time.time) / BossEntryDuration;
            bossTransform.position = new Vector3(
                0f,
                Mathf.Lerp(HalfHeight + 4f, hoverY, Mathf.SmoothStep(0f, 1f, entered)),
                0f);
            return;
        }

        if (bossFlashUntil > 0f && Time.time >= bossFlashUntil)
        {
            RestoreBossColors();
            bossFlashUntil = 0f;
        }

        if (bossPattern == BossPattern.Charge)
        {
            // The one pattern that fires nothing: the hull itself is the attack.
            Vector3 target = new Vector3(player.position.x, player.position.y, 0f);
            bossTransform.position = Vector3.MoveTowards(bossTransform.position, target, 8f * deltaTime);
        }
        else
        {
            float swayX = Mathf.Sin(bossSwayPhase * 0.75f) * Mathf.Max(0.5f, HalfWidth - 2.4f);
            float swayY = hoverY + Mathf.Sin(bossSwayPhase * 1.4f) * 0.5f;
            bossTransform.position = Vector3.Lerp(
                bossTransform.position,
                new Vector3(swayX, swayY, 0f),
                1f - Mathf.Exp(-3.2f * deltaTime));
        }

        if (Time.time >= bossPatternUntil)
        {
            ChooseNextBossPattern();
        }

        if (bossPattern != BossPattern.Charge && Time.time >= bossNextAction)
        {
            FireBossPattern(bossPattern);
            bossNextAction = Time.time + BossVolleyInterval(bossPattern);
        }

        float contact = bossRadius + PlayerHitRadius;
        if (((Vector2)bossTransform.position - (Vector2)player.position).sqrMagnitude <= contact * contact)
        {
            DamagePlayer();
        }
    }

    private void ChooseNextBossPattern()
    {
        if (bossPatterns == null || bossPatterns.Length == 0)
        {
            return;
        }

        BossPattern next = bossPattern;
        for (int guard = 0; guard < 12 && next == bossPattern; guard++)
        {
            next = bossPatterns[Random.Range(0, bossPatterns.Length)];
        }

        bossPattern = next;
        bossSpiralAngle = Random.Range(0f, 360f);
        bossPatternUntil = Time.time + BossPatternDuration(next) / BossAggression();
        bossNextAction = Time.time + 0.25f;
    }

    private static float BossPatternDuration(BossPattern pattern)
    {
        switch (pattern)
        {
            case BossPattern.Spiral:
                return 4f;
            case BossPattern.Charge:
                return 2.2f;
            case BossPattern.Summon:
                return 3.4f;
            default:
                return 4.6f;
        }
    }

    private float BossVolleyInterval(BossPattern pattern)
    {
        float interval;
        switch (pattern)
        {
            case BossPattern.AimedBurst:
                interval = 1.05f;
                break;
            case BossPattern.Ring:
                interval = 1.5f;
                break;
            case BossPattern.Spiral:
                interval = 0.13f;
                break;
            case BossPattern.WallGap:
                interval = 1.8f;
                break;
            case BossPattern.Summon:
                interval = 1.6f;
                break;
            default:
                interval = 1f;
                break;
        }

        return interval / BossAggression();
    }

    private void FireBossPattern(BossPattern pattern)
    {
        Vector2 origin = bossTransform.position;
        float aggression = BossAggression();

        switch (pattern)
        {
            case BossPattern.AimedBurst:
            {
                // Aimed fire leaves no safe spot, so it comes in short tight bursts
                // that force a reposition rather than as the bulk of the attack.
                Vector2 aim = ((Vector2)player.position - origin).normalized;
                if (aim.sqrMagnitude < 0.01f)
                {
                    aim = Vector2.down;
                }

                int count = aggression > 1.45f ? 5 : 3;
                for (int i = 0; i < count; i++)
                {
                    float offset = (i - (count - 1) * 0.5f) * 7f;
                    Vector2 direction = Quaternion.Euler(0f, 0f, offset) * aim;
                    SpawnEnemyShot(origin, direction * BossBulletSpeed(6.4f), 0.32f);
                }

                break;
            }

            case BossPattern.Ring:
            {
                // A true ring: evenly spaced, 360/n apart, so it expands as a wall
                // the player has to leave rather than enter.
                int count = 14 + Mathf.RoundToInt((aggression - 1f) * 12f);
                float step = 360f / count;
                for (int i = 0; i < count; i++)
                {
                    Vector2 direction = Quaternion.Euler(0f, 0f, bossSpiralAngle + i * step) * Vector2.down;
                    SpawnEnemyShot(origin, direction * BossBulletSpeed(4.7f), 0.3f);
                }

                break;
            }

            case BossPattern.Spiral:
            {
                // Rings of three whose base angle advances every volley - the standard
                // way a ring becomes a spiral.
                const int arms = 3;
                for (int i = 0; i < arms; i++)
                {
                    Vector2 direction = Quaternion.Euler(0f, 0f, bossSpiralAngle + i * (360f / arms)) * Vector2.down;
                    SpawnEnemyShot(origin, direction * BossBulletSpeed(5.3f), 0.27f);
                }

                bossSpiralAngle += 17f * aggression;
                break;
            }

            case BossPattern.WallGap:
            {
                // A full-width wall with exactly one opening to thread.
                const int count = 13;
                int gap = Random.Range(1, count - 2);
                float left = -HalfWidth + PlayfieldMargin;
                float span = (HalfWidth - PlayfieldMargin) * 2f;
                for (int i = 0; i < count; i++)
                {
                    if (i == gap || i == gap + 1)
                    {
                        continue;
                    }

                    float x = left + span * (i / (float)(count - 1));
                    SpawnEnemyShot(new Vector2(x, origin.y), Vector2.down * BossBulletSpeed(4.3f), 0.3f);
                }

                break;
            }

            case BossPattern.Summon:
                SpawnEnemyShip(new Vector2(
                    Mathf.Clamp(origin.x + Random.Range(-2.5f, 2.5f), -HalfWidth + PlayfieldMargin, HalfWidth - PlayfieldMargin),
                    HalfHeight + SpawnMargin));
                break;
        }
    }

    private void SpawnEnemyShot(Vector2 origin, Vector2 velocity, float size)
    {
        GameObject shotObject = new GameObject("Hostile Shot");
        shotObject.transform.position = origin;
        shotObject.transform.localScale = Vector3.one * size;
        SpriteRenderer renderer = shotObject.AddComponent<SpriteRenderer>();
        renderer.sprite = enemyShotSprite;
        renderer.color = bossBulletTint;
        renderer.sortingOrder = 15;
        enemyShots.Add(new EnemyShot(shotObject, velocity, size * 0.42f));
    }

    private void UpdateEnemyShots(float deltaTime)
    {
        float limitY = HalfHeight + 2.5f;
        float limitX = HalfWidth + 2.5f;
        for (int i = enemyShots.Count - 1; i >= 0; i--)
        {
            EnemyShot shot = enemyShots[i];
            shot.Lifetime -= deltaTime;
            Vector3 position = shot.Object.transform.position + (Vector3)(shot.Velocity * deltaTime);
            shot.Object.transform.position = position;

            if (Time.time >= invulnerableUntil)
            {
                float reach = shot.Radius + PlayerHitRadius;
                if (((Vector2)position - (Vector2)player.position).sqrMagnitude <= reach * reach)
                {
                    Destroy(shot.Object);
                    enemyShots.RemoveAt(i);
                    DamagePlayer();
                    continue;
                }
            }

            if (shot.Lifetime <= 0f || Mathf.Abs(position.x) > limitX || Mathf.Abs(position.y) > limitY)
            {
                Destroy(shot.Object);
                enemyShots.RemoveAt(i);
            }
        }
    }

    // Overload: a full-screen discharge. Wipes hostile fire, guts the wave, and takes
    // a real bite out of a boss. Kills it causes do not feed the meter back.
    private void FireUltimate()
    {
        if (ultimateCharge < 1f)
        {
            return;
        }

        ultimateCharge = 0f;

        for (int i = 0; i < enemyShots.Count; i++)
        {
            if (enemyShots[i].Object != null)
            {
                Destroy(enemyShots[i].Object);
            }
        }

        enemyShots.Clear();

        for (int i = enemies.Count - 1; i >= 0; i--)
        {
            Enemy enemy = enemies[i];
            enemy.Health -= UltimateDamage;
            if (enemy.Health > 0)
            {
                enemy.Renderer.color = new Color(1f, 0.85f, 0.7f);
                enemy.FlashUntil = Time.time + 0.12f;
                continue;
            }

            score += enemy.ScoreValue;
            Destroy(enemy.Object);
            enemies.RemoveAt(i);
        }

        if (bossObject != null && Time.time >= bossEntryUntil)
        {
            DamageBoss(UltimateDamage);
        }

        SpawnShockwave();
        upgradeMessage = "OVERLOAD";
        upgradeMessageUntil = Time.time + 1.6f;
    }

    private void SpawnShockwave()
    {
        GameObject waveObject = new GameObject("Overload");
        waveObject.transform.position = GetPlayerSpriteCenter();
        SpriteRenderer renderer = waveObject.AddComponent<SpriteRenderer>();
        renderer.sprite = glowSprite;
        renderer.sortingOrder = 24;
        renderer.color = new Color(0.6f, 0.95f, 1f, 0.85f);
        afterImages.Add(new AfterImage(waveObject, renderer, 0.55f, 0.6f, 18f, 0.85f));
    }

    private void DamagePlayer()
    {
        if (Time.time < invulnerableUntil)
        {
            return;
        }

        lives--;
        invulnerableUntil = Time.time + DamageFlashDuration;
        damageFlashUntil = Time.time + DamageFlashDuration;
        if (lives <= 0)
        {
            gameOver = true;
        }
    }

    // ---- HUD ---------------------------------------------------------------------

    // OnGUI works in full-window pixels with the origin top-left, while the camera
    // viewport is measured in bottom-left pixels. Mapping between them keeps the HUD
    // inside the playfield column instead of floating out over the black bars.
    private Rect PlayRect()
    {
        Rect pixels = gameCamera.pixelRect;
        return new Rect(pixels.x, Screen.height - pixels.yMax, pixels.width, pixels.height);
    }

    private void OnGUI()
    {
        Rect play = PlayRect();
        float pad = Mathf.Round(play.width * 0.05f);
        int bodySize = Mathf.Clamp(Mathf.RoundToInt(play.height / 40f), 11, 24);
        int titleSize = Mathf.Clamp(Mathf.RoundToInt(play.height / 17f), 20, 46);

        GUIStyle body = new GUIStyle(GUI.skin.label)
        {
            fontSize = bodySize,
            normal = { textColor = new Color(0.78f, 0.92f, 1f, 0.9f) }
        };
        GUIStyle title = new GUIStyle(GUI.skin.label)
        {
            fontSize = titleSize,
            fontStyle = FontStyle.Bold,
            normal = { textColor = Color.white }
        };

        DrawHud(play, pad, body, title);

        if (!started || paused || gameOver || phase == GamePhase.Victory)
        {
            DrawOverlay(play, pad, body, title);
        }
    }

    // Deliberately sparse. Score, hull and the current fire type are all that stay on
    // screen; upgrade levels are felt rather than read, and the level number only
    // flashes up when it actually changes.
    private void DrawHud(Rect play, float pad, GUIStyle body, GUIStyle title)
    {
        float line = body.fontSize * 1.7f;

        GUI.Label(new Rect(play.x + pad, play.y + pad, play.width * 0.6f, line), score.ToString("000000"), body);

        // Hull reads as three lit shields rather than three dots - roughly three times
        // the area of the old pips, and the filled ones carry their own glow.
        Texture2D hullIcon = fullRepairPickupSprite != null && fullRepairPickupSprite.texture != null
            ? fullRepairPickupSprite.texture
            : pipTexture;
        float pip = Mathf.Round(play.height * 0.042f);
        float gap = pip * 0.26f;
        for (int i = 0; i < MaxLives; i++)
        {
            Rect pipRect = new Rect(
                play.xMax - pad - pip - (MaxLives - 1 - i) * (pip + gap),
                play.y + pad,
                pip,
                pip);

            if (i < lives)
            {
                DrawGlow(pipRect, new Color(0.5f, 1f, 0.78f), 1.75f, 0.4f);
                GUI.color = new Color(0.62f, 1f, 0.82f, 0.98f);
            }
            else
            {
                GUI.color = new Color(0.5f, 0.78f, 0.9f, 0.14f);
            }

            GUI.DrawTexture(pipRect, hullIcon, ScaleMode.ScaleToFit);
        }

        GUI.color = Color.white;

        WeaponProfile profile = GetWeaponProfile(weaponType);
        float iconSize = Mathf.Round(play.height * 0.05f);
        Rect iconRect = new Rect(play.x + pad, play.yMax - pad - iconSize, iconSize, iconSize);
        DrawGlow(iconRect, profile.Tint, 2f, 0.34f);
        if (profile.Icon != null)
        {
            GUI.color = profile.Tint;
            GUI.DrawTexture(iconRect, profile.Icon, ScaleMode.ScaleToFit);
            GUI.color = Color.white;
        }

        GUIStyle weaponStyle = new GUIStyle(body)
        {
            fontStyle = FontStyle.Bold,
            normal = { textColor = profile.Tint }
        };
        GUI.Label(
            new Rect(iconRect.xMax + pad * 0.35f, iconRect.y + (iconSize - body.fontSize * 1.2f) * 0.5f, play.width * 0.6f, line),
            profile.Name,
            weaponStyle);

        float meterWidth = iconSize * 2.8f;

        // A fire type is on loan: a draining bar under the name says how much is left.
        if (weaponType != WeaponType.Bullet)
        {
            float left = Mathf.Clamp01((weaponExpiresAt - Time.time) / WeaponDuration);
            Rect timerRect = new Rect(iconRect.xMax + pad * 0.35f, iconRect.yMax - 4f, meterWidth * 0.72f, 3f);
            GUI.color = new Color(1f, 1f, 1f, 0.16f);
            GUI.DrawTexture(timerRect, Texture2D.whiteTexture);
            GUI.color = new Color(profile.Tint.r, profile.Tint.g, profile.Tint.b, 0.9f);
            GUI.DrawTexture(new Rect(timerRect.x, timerRect.y, timerRect.width * left, timerRect.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        // A thin bar is enough to tell the player the dash is back, without a readout.
        float remaining = dashReadyAt - Time.time;
        float charge = remaining <= 0f ? 1f : Mathf.Clamp01(1f - remaining / DashCooldown);
        Rect barRect = new Rect(iconRect.x, iconRect.y - Mathf.Round(body.fontSize * 0.6f), meterWidth, 3f);
        GUI.color = new Color(1f, 1f, 1f, 0.16f);
        GUI.DrawTexture(barRect, Texture2D.whiteTexture);
        GUI.color = charge >= 1f ? new Color(0.55f, 0.95f, 1f, 0.95f) : new Color(0.55f, 0.95f, 1f, 0.4f);
        GUI.DrawTexture(new Rect(barRect.x, barRect.y, barRect.width * charge, barRect.height), Texture2D.whiteTexture);
        GUI.color = Color.white;

        // Overload meter: thicker than the dash bar, and it pulses once it is armed.
        float ultHeight = Mathf.Max(7f, play.height * 0.011f);
        Rect ultRect = new Rect(barRect.x, barRect.y - ultHeight - 5f, meterWidth, ultHeight);
        GUI.color = new Color(1f, 1f, 1f, 0.14f);
        GUI.DrawTexture(ultRect, Texture2D.whiteTexture);

        bool armed = ultimateCharge >= 1f;
        if (armed)
        {
            float pulse = 0.72f + 0.28f * Mathf.Abs(Mathf.Sin(Time.time * 5f));
            DrawGlow(ultRect, new Color(1f, 0.84f, 0.35f), 1.5f, 0.3f * pulse);
            GUI.color = new Color(1f, 0.86f, 0.38f, pulse);
        }
        else
        {
            GUI.color = new Color(1f, 0.72f, 0.3f, 0.6f);
        }

        GUI.DrawTexture(new Rect(ultRect.x, ultRect.y, ultRect.width * ultimateCharge, ultRect.height), Texture2D.whiteTexture);
        GUI.color = Color.white;

        if (Time.time < upgradeMessageUntil)
        {
            GUI.Label(new Rect(play.x + pad, ultRect.y - line * 1.2f, play.width - pad * 2f, line), upgradeMessage, body);
        }

        if (Time.time < levelMessageUntil && started && !paused && !gameOver && phase == GamePhase.Wave)
        {
            GUI.Label(
                new Rect(play.x, play.y + play.height * 0.40f, play.width, title.fontSize * 1.8f),
                "LEVEL " + level,
                CenteredStyle(title));
        }

        if (!started || gameOver || phase == GamePhase.Victory)
        {
            return;
        }

        if (phase == GamePhase.Boss && bossObject != null)
        {
            DrawBossBar(play, pad, body);
        }
        else if (phase == GamePhase.Intermission)
        {
            DrawBossWarning(play, body, title);
        }
        else if (phase == GamePhase.Wave)
        {
            // A hairline along the top edge shows how much of the minute is left.
            float progress = Mathf.Clamp01(phaseTimer / WaveDuration);
            GUI.color = new Color(1f, 1f, 1f, 0.1f);
            GUI.DrawTexture(new Rect(play.x, play.y, play.width, 2f), Texture2D.whiteTexture);
            GUI.color = new Color(0.55f, 0.95f, 1f, 0.45f);
            GUI.DrawTexture(new Rect(play.x, play.y, play.width * progress, 2f), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }
    }

    private void DrawBossBar(Rect play, float pad, GUIStyle body)
    {
        float barWidth = play.width - pad * 2f;
        float barHeight = Mathf.Max(6f, play.height * 0.011f);
        float nameY = play.y + pad;
        float barY = nameY + body.fontSize * 1.7f;
        float fill = bossMaxHealth > 0 ? Mathf.Clamp01((float)bossHealth / bossMaxHealth) : 0f;

        GUIStyle nameStyle = new GUIStyle(body)
        {
            alignment = TextAnchor.UpperCenter,
            fontStyle = FontStyle.Bold,
            normal = { textColor = bossBulletTint }
        };
        GUI.Label(new Rect(play.x + pad, nameY, barWidth, body.fontSize * 1.6f), bossName, nameStyle);

        GUI.color = new Color(1f, 1f, 1f, 0.14f);
        GUI.DrawTexture(new Rect(play.x + pad, barY, barWidth, barHeight), Texture2D.whiteTexture);

        // Shades from the boss colour toward red as it runs out of hull.
        GUI.color = Color.Lerp(new Color(1f, 0.24f, 0.24f, 0.95f), bossBulletTint, fill);
        GUI.DrawTexture(new Rect(play.x + pad, barY, barWidth * fill, barHeight), Texture2D.whiteTexture);
        GUI.color = Color.white;
    }

    private void DrawBossWarning(Rect play, GUIStyle body, GUIStyle title)
    {
        BossProfile incoming = GetBossProfile(level);
        GUIStyle warnStyle = new GUIStyle(CenteredStyle(body))
        {
            fontStyle = FontStyle.Bold,
            normal = { textColor = new Color(1f, 0.48f, 0.42f) }
        };
        GUIStyle nameStyle = new GUIStyle(CenteredStyle(title))
        {
            normal = { textColor = incoming.Tint }
        };

        // Pulsed so it reads as an alarm rather than a caption.
        float pulse = 0.5f + 0.5f * Mathf.Abs(Mathf.Sin(Time.time * 4.5f));
        GUI.color = new Color(1f, 1f, 1f, pulse);
        GUI.Label(
            new Rect(play.x, play.y + play.height * 0.33f, play.width, body.fontSize * 2f),
            "READY FOR BOSS FIGHT",
            warnStyle);
        GUI.color = Color.white;

        GUI.Label(
            new Rect(play.x, play.y + play.height * 0.39f, play.width, title.fontSize * 1.8f),
            incoming.Name,
            nameStyle);
        GUI.Label(
            new Rect(play.x, play.y + play.height * 0.47f, play.width, body.fontSize * 2f),
            incoming.Title,
            CenteredStyle(body));
    }

    private void DrawOverlay(Rect play, float pad, GUIStyle body, GUIStyle title)
    {
        GUI.color = new Color(0.01f, 0.03f, 0.08f, 0.9f);
        GUI.DrawTexture(play, Texture2D.whiteTexture);
        GUI.color = Color.white;

        GUIStyle centeredTitle = CenteredStyle(title);
        GUIStyle centeredBody = CenteredStyle(body);
        GUIStyle dim = new GUIStyle(centeredBody)
        {
            normal = { textColor = new Color(0.55f, 0.7f, 0.85f, 0.85f) }
        };

        if (phase == GamePhase.Victory)
        {
            GUI.Label(new Rect(play.x, play.y + play.height * 0.34f, play.width, title.fontSize * 1.8f), "SECTOR CLEARED", centeredTitle);
            GUI.Label(
                new Rect(play.x + pad, play.y + play.height * 0.44f, play.width - pad * 2f, body.fontSize * 6f),
                "THANATOS PRIME is destroyed.\nAll three wardens have fallen.\n\nSCORE  " + score.ToString("000000") +
                "\nPress ENTER or click to fly again",
                centeredBody);
            return;
        }

        if (gameOver || paused)
        {
            string heading = gameOver ? "SHIP LOST" : "PAUSED";
            GUI.Label(new Rect(play.x, play.y + play.height * 0.38f, play.width, title.fontSize * 1.8f), heading, centeredTitle);
            GUI.Label(
                new Rect(play.x, play.y + play.height * 0.47f, play.width, body.fontSize * 4f),
                gameOver ? "SCORE  " + score.ToString("000000") + "\nPress ENTER or click to relaunch" : "Press ESC to resume",
                centeredBody);
            return;
        }

        float y = play.y + play.height * 0.09f;
        GUI.Label(new Rect(play.x, y, play.width, title.fontSize * 1.4f), "STARFALL", centeredTitle);
        y += title.fontSize * 1.25f;
        GUI.Label(new Rect(play.x, y, play.width, title.fontSize * 1.4f), "DEFENSE", centeredTitle);

        y = play.y + play.height * 0.27f;
        GUI.Label(new Rect(play.x, y, play.width, body.fontSize * 1.6f), "CONTROLS", dim);
        y += body.fontSize * 2f;
        GUI.Label(
            new Rect(play.x, y, play.width, body.fontSize * 7f),
            "MOVE      WASD / ARROWS\nDASH      SHIFT or RIGHT CLICK\nFIRE      SPACE or LEFT CLICK\nOVERLOAD  Q  (fills as you kill)\nPAUSE     ESC",
            centeredBody);

        y = play.y + play.height * 0.47f;
        GUI.Label(new Rect(play.x, y, play.width, body.fontSize * 1.6f), "FIRE TYPES  -  10 SECONDS EACH", dim);

        // Show the four icons up front so the one in the corner during play is already
        // familiar by the time the first weapon pickup lands.
        float iconTop = y + body.fontSize * 2f;
        float cell = play.width / 4f;
        float iconSize = Mathf.Min(cell * 0.44f, play.height * 0.045f);
        GUIStyle small = new GUIStyle(centeredBody)
        {
            fontSize = Mathf.Max(9, Mathf.RoundToInt(body.fontSize * 0.78f))
        };
        WeaponType[] showcase = { WeaponType.Bullet, WeaponType.Laser, WeaponType.Flame, WeaponType.Plasma };
        for (int i = 0; i < showcase.Length; i++)
        {
            WeaponProfile entry = GetWeaponProfile(showcase[i]);
            float centerX = play.x + cell * i + cell * 0.5f;
            Rect entryRect = new Rect(centerX - iconSize * 0.5f, iconTop, iconSize, iconSize);
            DrawGlow(entryRect, entry.Tint, 2f, 0.3f);
            if (entry.Icon != null)
            {
                GUI.color = entry.Tint;
                GUI.DrawTexture(entryRect, entry.Icon, ScaleMode.ScaleToFit);
                GUI.color = Color.white;
            }

            GUIStyle nameStyle = new GUIStyle(small) { normal = { textColor = entry.Tint } };
            GUI.Label(new Rect(play.x + cell * i, iconTop + iconSize + 4f, cell, small.fontSize * 1.6f), entry.Name, nameStyle);
        }

        float healRow = play.y + play.height * 0.63f;
        float healCell = play.width * 0.5f;
        float healIcon = Mathf.Min(healCell * 0.11f, play.height * 0.042f);
        DrawPickupLegend(repairPickupSprite, new Color(0.4f, 1f, 0.55f), "REPAIR  +1", play.x, healRow, healCell, healIcon, small);
        DrawPickupLegend(fullRepairPickupSprite, new Color(1f, 0.95f, 0.6f), "FULL REPAIR", play.x + healCell, healRow, healCell, healIcon, small);

        GUI.Label(
            new Rect(play.x + pad, play.y + play.height * 0.71f, play.width - pad * 2f, body.fontSize * 5f),
            "Rocks and interceptors fall straight down at you.\nBigger, cooler-coloured ships take far more killing.\nSurvive one minute, then face the warden of the sector.",
            centeredBody);

        if (GUI.Button(new Rect(play.x + play.width * 0.25f, play.y + play.height * 0.79f, play.width * 0.5f, body.fontSize * 2.6f), "START GAME"))
        {
            started = true;
            nextSpawnTime = Time.time + 0.5f;
        }

        GUI.Label(new Rect(play.x, play.y + play.height * 0.88f, play.width, body.fontSize * 1.8f), "Press ENTER or SPACE", dim);
    }

    // Icon plus caption, centred together inside a cell, used for the pickup legend.
    private void DrawPickupLegend(Sprite sprite, Color tint, string label, float x, float y, float cellWidth, float iconSize, GUIStyle style)
    {
        GUIStyle labelStyle = new GUIStyle(style)
        {
            alignment = TextAnchor.MiddleLeft,
            normal = { textColor = tint }
        };

        float textWidth = labelStyle.CalcSize(new GUIContent(label)).x;
        float startX = x + (cellWidth - (iconSize + 6f + textWidth)) * 0.5f;
        Rect iconRect = new Rect(startX, y, iconSize, iconSize);
        DrawGlow(iconRect, tint, 2f, 0.3f);
        if (sprite != null && sprite.texture != null)
        {
            GUI.color = tint;
            GUI.DrawTexture(iconRect, sprite.texture, ScaleMode.ScaleToFit);
            GUI.color = Color.white;
        }

        GUI.Label(new Rect(startX + iconSize + 6f, y, textWidth + 4f, iconSize), label, labelStyle);
    }

    // Tinted halo centred on an icon rect, so HUD icons glow the same way the
    // pickups do in the world.
    private void DrawGlow(Rect target, Color tint, float spread, float strength)
    {
        if (glowTexture == null)
        {
            return;
        }

        float size = Mathf.Max(target.width, target.height) * spread;
        GUI.color = new Color(tint.r, tint.g, tint.b, strength);
        GUI.DrawTexture(
            new Rect(target.center.x - size * 0.5f, target.center.y - size * 0.5f, size, size),
            glowTexture);
        GUI.color = Color.white;
    }

    private static GUIStyle CenteredStyle(GUIStyle source)
    {
        GUIStyle style = new GUIStyle(source);
        style.alignment = TextAnchor.MiddleCenter;
        return style;
    }

    // ---- Data --------------------------------------------------------------------

    private sealed class Enemy
    {
        public readonly GameObject Object;
        public readonly Vector2 Velocity;
        public readonly float Radius;
        public readonly SpriteRenderer Renderer;
        public readonly Color OriginalColor;
        public readonly bool IsShip;
        public readonly int ScoreValue;
        public readonly float DropChance;
        public int Health;
        public float FlashUntil;

        public Enemy(GameObject gameObject, Vector2 velocity, float radius, int health, SpriteRenderer renderer,
            int scoreValue, float dropChance, bool isShip = false)
        {
            Object = gameObject;
            Velocity = velocity;
            Radius = radius;
            Health = health;
            Renderer = renderer;
            OriginalColor = renderer.color;
            ScoreValue = scoreValue;
            DropChance = dropChance;
            IsShip = isShip;
        }
    }

    private sealed class Shot
    {
        private readonly List<Enemy> hitEnemies = new List<Enemy>();

        public readonly GameObject Object;
        public readonly Vector2 Velocity;
        public readonly int Damage;
        public readonly float HitRadius;
        public float Lifetime;
        public int Pierce;
        public bool HitBoss;

        public Shot(GameObject gameObject, Vector2 velocity, float lifetime, int damage, float hitRadius, int pierce)
        {
            Object = gameObject;
            Velocity = velocity;
            Lifetime = lifetime;
            Damage = damage;
            HitRadius = hitRadius;
            Pierce = pierce;
        }

        public bool HasHit(Enemy enemy)
        {
            return hitEnemies.Contains(enemy);
        }

        public void MarkHit(Enemy enemy)
        {
            hitEnemies.Add(enemy);
        }
    }

    private sealed class Pickup
    {
        public readonly GameObject Object;
        public readonly Vector2 Velocity;
        public readonly PickupKind Kind;
        public readonly WeaponType GrantedWeapon;
        public float Lifetime = 14f;

        public Transform Halo;
        public SpriteRenderer HaloRenderer;
        public Transform Ring;
        public Transform Icon;
        public SpriteRenderer IconRenderer;
        public Color Tint = Color.white;
        public float Size = 0.6f;
        public float Seed;

        public Pickup(GameObject gameObject, Vector2 velocity, PickupKind kind, WeaponType grantedWeapon)
        {
            Object = gameObject;
            Velocity = velocity;
            Kind = kind;
            GrantedWeapon = grantedWeapon;
        }
    }

    private sealed class EnemyShot
    {
        public readonly GameObject Object;
        public readonly Vector2 Velocity;
        public readonly float Radius;
        public float Lifetime = 9f;

        public EnemyShot(GameObject gameObject, Vector2 velocity, float radius)
        {
            Object = gameObject;
            Velocity = velocity;
            Radius = radius;
        }
    }

    private sealed class AfterImage
    {
        public readonly GameObject Object;
        public readonly SpriteRenderer Renderer;
        public readonly float TotalLife;
        public readonly float StartScale;
        public readonly float EndScale;
        public readonly float StartAlpha;
        public float Life;

        public AfterImage(GameObject gameObject, SpriteRenderer renderer, float life,
            float startScale, float endScale, float startAlpha)
        {
            Object = gameObject;
            Renderer = renderer;
            TotalLife = life;
            Life = life;
            StartScale = startScale;
            EndScale = endScale;
            StartAlpha = startAlpha;
        }
    }

    private sealed class StarLayer
    {
        private readonly Transform[] tiles;
        private readonly float parallax;
        private readonly float height;

        public StarLayer(Transform[] tiles, float parallax, float height)
        {
            this.tiles = tiles;
            this.parallax = parallax;
            this.height = height;
        }

        public void ResetPosition()
        {
            for (int i = 0; i < tiles.Length; i++)
            {
                if (tiles[i] != null)
                {
                    tiles[i].position = new Vector3(0f, height * i, 0f);
                }
            }
        }

        public void Scroll(float distance)
        {
            float step = distance * parallax;
            for (int i = 0; i < tiles.Length; i++)
            {
                if (tiles[i] == null)
                {
                    continue;
                }

                Vector3 position = tiles[i].position;
                position.y -= step;
                if (position.y <= -height)
                {
                    position.y += height * tiles.Length;
                }

                tiles[i].position = position;
            }
        }
    }

    private sealed class BackgroundLayer
    {
        private readonly Transform target;
        private readonly List<Transform> decorations = new List<Transform>();
        private readonly List<Vector3> startingPositions = new List<Vector3>();
        private Vector3 offset;
        public float StartingY { get; private set; }

        public BackgroundLayer(Transform transform)
        {
            target = transform;
            StartingY = transform.position.y;
            AddDecoration(transform);
        }

        public void AddDecoration(Transform decoration)
        {
            if (decoration == null || decorations.Contains(decoration))
            {
                return;
            }

            decorations.Add(decoration);
            startingPositions.Add(decoration.position);
        }

        public void ResetPosition()
        {
            offset = Vector3.zero;
            Apply();
        }

        // Slide the whole layer - nebula plus every rock parented to it - downward,
        // then lift it a full loop once it has fallen clear of the view.
        public void Scroll(float distance, float wrapBelow, float loopDistance)
        {
            if (target == null)
            {
                return;
            }

            offset.y -= distance;
            if (StartingY + offset.y < wrapBelow)
            {
                offset.y += loopDistance;
            }

            Apply();
        }

        private void Apply()
        {
            for (int i = 0; i < decorations.Count; i++)
            {
                if (decorations[i] != null)
                {
                    decorations[i].position = startingPositions[i] + offset;
                }
            }
        }
    }
}
