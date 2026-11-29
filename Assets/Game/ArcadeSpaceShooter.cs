using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

public sealed class ArcadeSpaceShooter : MonoBehaviour
{
    private const float PlayerSpeed = 6f;
    private const float ShotSpeed = 14f;
    private const float BackgroundLoopDistance = 126f;
    private const int MaxLevel = 3;
    private const int MaxWeaponLevel = 3;

    private readonly List<Enemy> enemies = new List<Enemy>();
    private readonly List<Shot> shots = new List<Shot>();
    private readonly List<Pickup> pickups = new List<Pickup>();
    private readonly List<Sprite> asteroidSprites = new List<Sprite>();
    private readonly List<SpriteRenderer> sceneAsteroids = new List<SpriteRenderer>();
    private readonly Dictionary<SpriteRenderer, Color> sceneAsteroidColors = new Dictionary<SpriteRenderer, Color>();
    private readonly List<BackgroundLayer> backgroundLayers = new List<BackgroundLayer>();
    private Camera gameCamera;
    private Transform player;
    private Transform scenePlayerShip;
    private SpriteRenderer[] playerRenderers;
    private Sprite playerSprite;
    private Sprite generatedShipSprite;
    private Sprite generatedShotSprite;
    private Sprite generatedPickupSprite;
    private Sprite asteroidSprite;
    private Sprite generatedAsteroidSprite;
    private Texture2D generatedShipTexture;
    private Texture2D generatedShotTexture;
    private Texture2D generatedPickupTexture;
    private Texture2D generatedAsteroidTexture;
    private float nextSpawnTime;
    private float nextShotTime;
    private float nextPickupTime;
    private float invulnerableUntil;
    private float upgradeMessageUntil;
    private Vector3 cameraVelocity;
    private int score;
    private int lives;
    private int level;
    private int weaponLevel;
    private bool started;
    private bool paused;
    private bool gameOver;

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
        gameCamera.orthographicSize = 5f;
        gameCamera.transform.position = new Vector3(0f, 0f, -10f);
        gameCamera.backgroundColor = new Color(0.015f, 0.025f, 0.07f);

        CreateSprites();
        StartNewGame();
    }

    private void OnDestroy()
    {
        if (generatedShipSprite != null)
        {
            Destroy(generatedShipSprite);
        }

        if (generatedShotSprite != null)
        {
            Destroy(generatedShotSprite);
        }

        if (generatedPickupSprite != null)
        {
            Destroy(generatedPickupSprite);
        }

        if (generatedAsteroidSprite != null)
        {
            Destroy(generatedAsteroidSprite);
        }

        if (generatedShipTexture != null)
        {
            Destroy(generatedShipTexture);
        }

        if (generatedShotTexture != null)
        {
            Destroy(generatedShotTexture);
        }

        if (generatedPickupTexture != null)
        {
            Destroy(generatedPickupTexture);
        }

        if (generatedAsteroidTexture != null)
        {
            Destroy(generatedAsteroidTexture);
        }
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

        SpriteRenderer[] sceneSprites = FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None);
        List<SpriteRenderer> nebulaRenderers = new List<SpriteRenderer>();
        for (int i = 0; i < sceneSprites.Length; i++)
        {
            SpriteRenderer sceneSprite = sceneSprites[i];
            if (sceneSprite.name.Contains("Nebula"))
            {
                sceneSprite.sortingOrder = -100;
                nebulaRenderers.Add(sceneSprite);
            }

            if (sceneSprite.name.Contains("Earthlike") || sceneSprite.name.Contains("Primordial"))
            {
                Vector3 planetPosition = sceneSprite.transform.position;
                planetPosition.x = Mathf.Clamp(planetPosition.x, -4f, 4f);
                sceneSprite.transform.position = planetPosition;
                sceneSprite.sortingOrder = 5;
            }

            bool isPlanetSprite = sceneSprite.name.Contains("Earthlike") || sceneSprite.name.Contains("Primordial");
            if (!isPlanetSprite && sceneSprite.name.Contains("Asteroid") && sceneSprite.sprite != null)
            {
                sceneAsteroids.Add(sceneSprite);
                sceneAsteroidColors.Add(sceneSprite, sceneSprite.color);
                if (!asteroidSprites.Contains(sceneSprite.sprite))
                {
                    asteroidSprites.Add(sceneSprite.sprite);
                }
            }
        }

        for (int i = 0; i < nebulaRenderers.Count; i++)
        {
            backgroundLayers.Add(new BackgroundLayer(nebulaRenderers[i].transform));
        }

        for (int i = 0; i < sceneSprites.Length; i++)
        {
            SpriteRenderer sceneSprite = sceneSprites[i];
            if (backgroundLayers.Count == 0)
            {
                break;
            }

            if (sceneSprite.name.Contains("Fighter") || sceneSprite.name.Contains("Weapon") ||
                (scenePlayerShip != null && sceneSprite.transform.IsChildOf(scenePlayerShip)))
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
            generatedShipTexture = CreatePolygonTexture(
                new Vector2[] { new Vector2(0.5f, 1f), new Vector2(0.68f, 0.22f), new Vector2(0.5f, 0.36f), new Vector2(0.32f, 0.22f) },
                new Color(0.2f, 0.9f, 1f),
                64);
            generatedShipSprite = Sprite.Create(generatedShipTexture, new Rect(0f, 0f, 64f, 64f), new Vector2(0.5f, 0.5f), 64f);
            playerSprite = generatedShipSprite;
        }

        generatedShotTexture = CreateCircleTexture(new Color(0.4f, 0.95f, 1f), 16);
        generatedShotSprite = Sprite.Create(generatedShotTexture, new Rect(0f, 0f, 16f, 16f), new Vector2(0.5f, 0.5f), 16f);
        generatedPickupTexture = CreatePolygonTexture(
            new Vector2[]
            {
                new Vector2(0.5f, 1f),
                new Vector2(0.72f, 0.66f),
                new Vector2(0.61f, 0.12f),
                new Vector2(0.5f, 0.28f),
                new Vector2(0.39f, 0.12f),
                new Vector2(0.28f, 0.66f)
            },
            new Color(1f, 0.75f, 0.18f),
            64);
        generatedPickupSprite = Sprite.Create(generatedPickupTexture, new Rect(0f, 0f, 64f, 64f), new Vector2(0.5f, 0.5f), 64f);
        if (asteroidSprite == null)
        {
            generatedAsteroidTexture = CreateRockTexture();
            generatedAsteroidSprite = Sprite.Create(generatedAsteroidTexture, new Rect(0f, 0f, 64f, 64f), new Vector2(0.5f, 0.5f), 32f);
            asteroidSprite = generatedAsteroidSprite;
        }
    }

    private static Texture2D CreatePolygonTexture(Vector2[] vertices, Color color, int size)
    {
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Color clear = new Color(0f, 0f, 0f, 0f);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 point = new Vector2((x + 0.5f) / size, (y + 0.5f) / size);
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

                texture.SetPixel(x, y, inside ? color : clear);
            }
        }

        texture.filterMode = FilterMode.Bilinear;
        texture.Apply();
        return texture;
    }

    private static Texture2D CreateCircleTexture(Color color, int size)
    {
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        float radius = size * 0.42f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                texture.SetPixel(x, y, Vector2.Distance(new Vector2(x, y), center) <= radius
                    ? color
                    : new Color(0f, 0f, 0f, 0f));
            }
        }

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

    private void StartNewGame()
    {
        for (int i = 0; i < enemies.Count; i++)
        {
            if (enemies[i].Object != null)
            {
                if (enemies[i].IsSceneRock)
                {
                    if (enemies[i].Renderer != null)
                    {
                        enemies[i].Renderer.enabled = true;
                        enemies[i].Renderer.color = enemies[i].OriginalColor;
                    }
                }
                else
                {
                    Destroy(enemies[i].Object);
                }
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

        enemies.Clear();
        shots.Clear();
        pickups.Clear();
        if (player != null && scenePlayerShip == null)
        {
            Destroy(player.gameObject);
        }

        score = 0;
        lives = 3;
        nextSpawnTime = Time.time + 1f;
        invulnerableUntil = 0f;
        gameOver = false;
        paused = false;
        level = 1;
        weaponLevel = 1;
        started = false;
        upgradeMessageUntil = 0f;
        cameraVelocity = Vector3.zero;
        nextPickupTime = Time.time + 10f;

        if (scenePlayerShip != null)
        {
            player = scenePlayerShip;
            player.position = Vector3.zero;
            player.rotation = Quaternion.identity;
            player.localScale = Vector3.one * 0.3f;
            playerRenderers = player.GetComponentsInChildren<SpriteRenderer>();
        }
        else
        {
            GameObject playerObject = new GameObject("Player Ship");
            player = playerObject.transform;
            SpriteRenderer playerRenderer = playerObject.AddComponent<SpriteRenderer>();
            playerRenderer.sprite = playerSprite;
            playerRenderer.color = Color.white;
            playerRenderer.sortingOrder = 20;
            FitSprite(playerObject.transform, playerSprite, 0.9f);
            playerRenderers = new SpriteRenderer[] { playerRenderer };
            player.position = Vector3.zero;
        }

        for (int i = 0; i < backgroundLayers.Count; i++)
        {
            backgroundLayers[i].ResetPosition();
        }

        for (int i = 0; i < sceneAsteroids.Count; i++)
        {
            SpriteRenderer renderer = sceneAsteroids[i];
            if (renderer == null)
            {
                continue;
            }

            string rendererName = renderer.name ?? string.Empty;
            if (rendererName.Contains("Earthlike") || rendererName.Contains("Primordial"))
            {
                continue;
            }

            renderer.enabled = true;
            renderer.color = sceneAsteroidColors[renderer];
            float radius = Mathf.Max(renderer.bounds.extents.x, renderer.bounds.extents.y);
            enemies.Add(new Enemy(renderer.gameObject, Vector2.zero, radius, 2, renderer, true));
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
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame && !gameOver)
        {
            paused = !paused;
        }

        if (gameOver)
        {
            if ((keyboard != null && keyboard.enterKey.wasPressedThisFrame) ||
                (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame))
            {
                StartNewGame();
                started = true;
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
        level = Mathf.Min(MaxLevel, Mathf.Max(level, Mathf.FloorToInt(Mathf.Max(0f, player.position.y) / 40f) + 1));
        UpdatePlayer(deltaTime, keyboard);
        UpdateShots(deltaTime);
        UpdateEnemies(deltaTime);
        UpdatePickups(deltaTime);

        if (Time.time >= nextSpawnTime)
        {
            int rocksPerWave = level;
            for (int i = 0; i < rocksPerWave; i++)
            {
                SpawnEnemy();
            }

            nextSpawnTime = Time.time + Mathf.Max(0.65f, 1.7f - level * 0.2f);
        }

        if (Time.time >= nextPickupTime && pickups.Count == 0)
        {
            SpawnPickup();
            nextPickupTime = Time.time + 16f;
        }
    }

    private void LateUpdate()
    {
        if (player == null || gameCamera == null)
        {
            return;
        }

        Vector3 wantedPosition = new Vector3(player.position.x, player.position.y, -10f);
        gameCamera.transform.position = Vector3.SmoothDamp(
            gameCamera.transform.position,
            wantedPosition,
            ref cameraVelocity,
            0.12f);

        for (int i = 0; i < backgroundLayers.Count; i++)
        {
            backgroundLayers[i].KeepNear(gameCamera.transform.position);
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

        Vector2 position = (Vector2)player.position + movement * PlayerSpeed * deltaTime;
        player.position = position;

        Vector2 shipCenter = GetPlayerSpriteCenter();
        Vector2 aim = GetAimPoint(gamepad) - shipCenter;
        if (aim.sqrMagnitude > 0.01f)
        {
            player.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(aim.y, aim.x) * Mathf.Rad2Deg - 90f);
        }

        bool firing = Mouse.current != null && Mouse.current.leftButton.isPressed;
        firing |= keyboard != null && keyboard.spaceKey.isPressed;
        firing |= gamepad != null && gamepad.rightTrigger.isPressed;
        if (firing && Time.time >= nextShotTime)
        {
            FireWeapon(aim);
            nextShotTime = Time.time + Mathf.Lerp(0.2f, 0.08f, (weaponLevel - 1f) / (MaxWeaponLevel - 1f));
        }
    }

    private Vector2 GetAimPoint(Gamepad gamepad)
    {
        if (gamepad != null && gamepad.rightStick.ReadValue().sqrMagnitude > 0.05f)
        {
            return (Vector2)player.position + gamepad.rightStick.ReadValue() * 5f;
        }

        if (Mouse.current != null)
        {
            Vector3 mouse = Mouse.current.position.ReadValue();
            Vector3 world = gameCamera.ScreenToWorldPoint(new Vector3(mouse.x, mouse.y, -gameCamera.transform.position.z));
            return world;
        }

        if (gamepad != null)
        {
            return (Vector2)player.position + gamepad.rightStick.ReadValue() * 5f;
        }

        return (Vector2)player.position + Vector2.up;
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

    private void FireShot(Vector2 direction)
    {
        if (direction.sqrMagnitude < 0.01f)
        {
            direction = Vector2.up;
        }

        direction.Normalize();
        GameObject shotObject = new GameObject("Player Shot");
        shotObject.transform.position = GetPlayerSpriteCenter();
        shotObject.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90f);
        shotObject.transform.localScale = Vector3.one * 0.16f;
        SpriteRenderer renderer = shotObject.AddComponent<SpriteRenderer>();
        renderer.sprite = generatedShotSprite;
        renderer.color = weaponLevel == 1
            ? new Color(0.4f, 0.95f, 1f)
            : weaponLevel == 2 ? new Color(1f, 0.78f, 0.24f) : new Color(1f, 0.38f, 0.68f);
        renderer.sortingOrder = 21;
        shots.Add(new Shot(shotObject, direction * ShotSpeed));
    }

    private void FireWeapon(Vector2 direction)
    {
        int shotCount = weaponLevel;
        float spread = weaponLevel == 2 ? 5f : 7f;
        for (int i = 0; i < shotCount; i++)
        {
            float angleOffset = shotCount == 1 ? 0f : (i - (shotCount - 1) * 0.5f) * spread;
            Vector2 shotDirection = Quaternion.Euler(0f, 0f, angleOffset) * direction;
            FireShot(shotDirection);
        }
    }

    private void SpawnEnemy()
    {
        if (scenePlayerShip != null && level >= 2 && Random.value < 0.35f)
        {
            SpawnEnemyShip();
            return;
        }

        Vector2 spawnOffset = Random.insideUnitCircle.normalized * 6.2f;
        Vector2 spawn = (Vector2)player.position + spawnOffset;
        GameObject enemyObject = new GameObject("Hostile Asteroid");
        enemyObject.transform.position = spawn;
        enemyObject.transform.localScale = Vector3.one * Random.Range(0.75f, 1.25f);
        SpriteRenderer renderer = enemyObject.AddComponent<SpriteRenderer>();
        renderer.sprite = asteroidSprites.Count > 0
            ? asteroidSprites[Random.Range(0, asteroidSprites.Count)]
            : asteroidSprite;
        renderer.color = new Color(1f, Random.Range(0.45f, 0.72f), Random.Range(0.38f, 0.55f));
        renderer.sortingOrder = 10;

        Vector2 direction = ((Vector2)player.position - spawn).normalized;
        float speed = Random.Range(1.1f, 1.8f) + level * 0.12f;
        float radius = Mathf.Max(renderer.bounds.extents.x, renderer.bounds.extents.y);
        int health = level == MaxLevel ? 2 : 1;
        enemies.Add(new Enemy(enemyObject, direction * speed, radius, health, renderer));
    }

    private void SpawnEnemyShip()
    {
        Vector2 spawnOffset = Random.insideUnitCircle.normalized * 6.2f;
        Vector2 spawn = (Vector2)player.position + spawnOffset;
        Vector2 direction = ((Vector2)player.position - spawn).normalized;
        GameObject enemyObject = Instantiate(scenePlayerShip.gameObject, spawn, Quaternion.identity);
        enemyObject.name = "Hostile Interceptor";
        enemyObject.transform.localScale = Vector3.one * 0.24f;
        enemyObject.transform.rotation = Quaternion.Euler(
            0f,
            0f,
            Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90f);

        SpriteRenderer[] renderers = enemyObject.GetComponentsInChildren<SpriteRenderer>();
        SpriteRenderer mainRenderer = null;
        Bounds bounds = new Bounds(spawn, Vector3.zero);
        bool hasBounds = false;
        for (int i = 0; i < renderers.Length; i++)
        {
            SpriteRenderer renderer = renderers[i];
            if (!renderer.enabled || renderer.sprite == null)
            {
                continue;
            }

            renderer.color = new Color(1f, 0.35f, 0.42f, renderer.color.a);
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

        float speed = Random.Range(1.3f, 1.9f) + level * 0.12f;
        float radius = Mathf.Max(bounds.extents.x, bounds.extents.y);
        enemies.Add(new Enemy(enemyObject, direction * speed, radius, 2, mainRenderer, isShip: true));
    }

    private void UpdateShots(float deltaTime)
    {
        for (int i = shots.Count - 1; i >= 0; i--)
        {
            Shot shot = shots[i];
            shot.Lifetime -= deltaTime;
            shot.Object.transform.position += (Vector3)(shot.Velocity * deltaTime);
            bool hit = false;
            for (int j = enemies.Count - 1; j >= 0; j--)
            {
                Enemy enemy = enemies[j];
                if (((Vector2)enemy.Object.transform.position - (Vector2)shot.Object.transform.position).sqrMagnitude
                    <= enemy.Radius * enemy.Radius)
                {
                    enemy.Health -= weaponLevel;
                    enemy.Renderer.color = new Color(1f, 0.45f, 0.35f);
                    if (enemy.Health <= 0)
                    {
                        Vector2 enemyPosition = enemy.Object.transform.position;
                        RemoveEnemy(enemy);
                        enemies.RemoveAt(j);
                        score += 10;
                        if (Random.value < 0.25f && pickups.Count == 0)
                        {
                            SpawnPickupAt(enemyPosition);
                        }
                    }
                    else
                    {
                        enemy.Renderer.color = enemy.OriginalColor;
                    }

                    hit = true;
                    break;
                }
            }

            if (hit || shot.Lifetime <= 0f || !IsVisible(shot.Object.transform.position))
            {
                Destroy(shot.Object);
                shots.RemoveAt(i);
            }
        }
    }

    private void SpawnPickup()
    {
        Vector2 offset = Random.insideUnitCircle.normalized * 3.5f;
        SpawnPickupAt((Vector2)player.position + offset);
    }

    private void SpawnPickupAt(Vector2 position)
    {
        GameObject pickupObject = new GameObject("Missile Upgrade");
        pickupObject.transform.position = position;
        pickupObject.transform.localScale = Vector3.one * 0.65f;
        SpriteRenderer renderer = pickupObject.AddComponent<SpriteRenderer>();
        renderer.sprite = generatedPickupSprite;
        renderer.color = Color.white;
        renderer.sortingOrder = 19;
        pickups.Add(new Pickup(pickupObject));
    }

    private void UpdatePickups(float deltaTime)
    {
        Vector2 playerPosition = player.position;
        for (int i = pickups.Count - 1; i >= 0; i--)
        {
            Pickup pickup = pickups[i];
            pickup.Lifetime -= deltaTime;
            pickup.Object.transform.Rotate(0f, 0f, 90f * deltaTime);
            Vector2 pickupPosition = pickup.Object.transform.position;
            if ((pickupPosition - playerPosition).sqrMagnitude <= 0.75f * 0.75f)
            {
                weaponLevel = Mathf.Min(MaxWeaponLevel, weaponLevel + 1);
                score += 25;
                upgradeMessageUntil = Time.time + 2f;
                Destroy(pickup.Object);
                pickups.RemoveAt(i);
                nextPickupTime = Time.time + 8f;
            }
            else if (pickup.Lifetime <= 0f || !IsVisible(pickup.Object.transform.position, 0.2f))
            {
                Destroy(pickup.Object);
                pickups.RemoveAt(i);
            }
        }
    }

    private void UpdateEnemies(float deltaTime)
    {
        for (int i = enemies.Count - 1; i >= 0; i--)
        {
            Enemy enemy = enemies[i];
            enemy.Object.transform.position += (Vector3)(enemy.Velocity * deltaTime);
            if (enemy.IsShip)
            {
                enemy.Object.transform.rotation = Quaternion.Euler(
                    0f,
                    0f,
                    Mathf.Atan2(enemy.Velocity.y, enemy.Velocity.x) * Mathf.Rad2Deg - 90f);
            }
            else
            {
                enemy.Object.transform.Rotate(0f, 0f, 35f * deltaTime);
            }
            Vector2 difference = (Vector2)enemy.Object.transform.position - (Vector2)player.position;
            if (difference.sqrMagnitude <= (enemy.Radius + 0.35f) * (enemy.Radius + 0.35f) &&
                Time.time >= invulnerableUntil)
            {
                RemoveEnemy(enemy);
                enemies.RemoveAt(i);
                lives--;
                invulnerableUntil = Time.time + 1.2f;
                if (lives <= 0)
                {
                    gameOver = true;
                }

                continue;
            }

            if (!enemy.IsSceneRock && !IsVisible(enemy.Object.transform.position, 1f))
            {
                RemoveEnemy(enemy);
                enemies.RemoveAt(i);
            }
        }
    }

    private static void RemoveEnemy(Enemy enemy)
    {
        if (enemy.IsSceneRock)
        {
            enemy.Renderer.enabled = false;
        }
        else
        {
            Destroy(enemy.Object);
        }
    }

    private bool IsVisible(Vector3 position, float padding = 0f)
    {
        Vector3 viewport = gameCamera.WorldToViewportPoint(position);
        return viewport.x >= -padding && viewport.x <= 1f + padding &&
               viewport.y >= -padding && viewport.y <= 1f + padding;
    }

    private void OnGUI()
    {
        GUIStyle title = new GUIStyle(GUI.skin.label)
        {
            fontSize = Mathf.Clamp(Screen.height / 24, 20, 34),
            fontStyle = FontStyle.Bold,
            normal = { textColor = Color.white }
        };
        GUIStyle text = new GUIStyle(GUI.skin.label)
        {
            fontSize = Mathf.Clamp(Screen.height / 48, 14, 20),
            normal = { textColor = new Color(0.72f, 0.9f, 1f) }
        };

        GUI.Label(new Rect(22f, 16f, 450f, 46f), "STARFALL  //  DEFENSE", title);
        GUI.Label(new Rect(24f, 61f, 740f, 30f), "SCORE  " + score.ToString("0000") + "     LEVEL  " + level + " / " + MaxLevel + "     HULL  " + lives + "     WEAPON  " + weaponLevel, text);
        if (Time.time < upgradeMessageUntil)
        {
            GUI.Label(new Rect(24f, 91f, 400f, 28f), "MISSILE COLLECTED - WEAPON UPGRADED!", text);
        }

        GUI.Label(new Rect(24f, Screen.height - 38f, 780f, 26f), "WASD / ARROWS: FLY     MOUSE: AIM     CLICK / SPACE: FIRE     COLLECT MISSILES: UPGRADE     ESC: PAUSE", text);

        if (!started || paused || gameOver)
        {
            GUI.color = new Color(0.01f, 0.03f, 0.08f, 0.88f);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
            if (!started && !gameOver)
            {
                GUI.Label(new Rect(0f, Screen.height * 0.19f, Screen.width, 55f), "STARFALL // DEFENSE", CenteredStyle(title));
                GUI.Label(new Rect(0f, Screen.height * 0.30f, Screen.width, 36f), "CONTROLS", CenteredStyle(text));
                GUI.Label(new Rect(0f, Screen.height * 0.36f, Screen.width, 90f),
                    "WASD / ARROWS  -  Fly freely through space\nMOUSE  -  Aim     LEFT CLICK / SPACE  -  Fire\nESC  -  Pause     Collect gold missiles  -  Upgrade your weapon",
                    CenteredStyle(text));
                GUI.Label(new Rect(0f, Screen.height * 0.49f, Screen.width, 36f), "RULES", CenteredStyle(text));
                GUI.Label(new Rect(0f, Screen.height * 0.55f, Screen.width, 75f),
                    "Destroy asteroids to score. Avoid collisions; you have 3 hull points.\nFly upward to advance through 3 levels. Each level adds more enemies.\nMissile pickups upgrade your weapon up to level 3.",
                    CenteredStyle(text));
                if (GUI.Button(new Rect(Screen.width * 0.4f, Screen.height * 0.69f, Screen.width * 0.2f, 42f), "START GAME"))
                {
                    started = true;
                    nextSpawnTime = Time.time + 0.5f;
                }

                GUI.Label(new Rect(0f, Screen.height * 0.78f, Screen.width, 30f), "Press ENTER or SPACE to start", CenteredStyle(text));
            }
            else
            {
                string heading = gameOver ? "SHIP LOST" : "PAUSED";
                string message = gameOver ? "Score: " + score + "   -   Press ENTER or click to relaunch" : "Press ESC to resume";
                GUI.Label(new Rect(0f, Screen.height * 0.38f, Screen.width, 55f), heading, CenteredStyle(title));
                GUI.Label(new Rect(0f, Screen.height * 0.48f, Screen.width, 40f), message, CenteredStyle(text));
            }
        }
    }

    private static GUIStyle CenteredStyle(GUIStyle source)
    {
        GUIStyle style = new GUIStyle(source);
        style.alignment = TextAnchor.MiddleCenter;
        return style;
    }

    private sealed class Enemy
    {
        public readonly GameObject Object;
        public readonly Vector2 Velocity;
        public readonly float Radius;
        public readonly SpriteRenderer Renderer;
        public readonly Color OriginalColor;
        public readonly bool IsSceneRock;
        public readonly bool IsShip;
        public int Health;

        public Enemy(GameObject gameObject, Vector2 velocity, float radius, int health, SpriteRenderer renderer, bool isSceneRock = false, bool isShip = false)
        {
            Object = gameObject;
            Velocity = velocity;
            Radius = radius;
            Health = health;
            Renderer = renderer;
            OriginalColor = renderer.color;
            IsSceneRock = isSceneRock;
            IsShip = isShip;
        }
    }

    private sealed class Shot
    {
        public readonly GameObject Object;
        public readonly Vector2 Velocity;
        public float Lifetime = 2f;

        public Shot(GameObject gameObject, Vector2 velocity)
        {
            Object = gameObject;
            Velocity = velocity;
        }
    }

    private sealed class Pickup
    {
        public readonly GameObject Object;
        public float Lifetime = 12f;

        public Pickup(GameObject gameObject)
        {
            Object = gameObject;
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
            for (int i = 0; i < decorations.Count; i++)
            {
                if (decorations[i] != null)
                {
                    decorations[i].position = startingPositions[i];
                }
            }
        }

        public void KeepNear(Vector3 cameraPosition)
        {
            if (target == null)
            {
                return;
            }

            Vector3 position = target.position;
            Vector3 previousOffset = offset;
            if (position.y < cameraPosition.y - 65f)
            {
                offset.y += BackgroundLoopDistance;
            }

            if (Mathf.Abs(position.x - cameraPosition.x) > 20f)
            {
                offset.x += cameraPosition.x - position.x;
            }

            if (previousOffset != offset)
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
}
