using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;
#if UNITY_EDITOR
using UnityEditor;
#endif

public enum AIDifficulty { Easy, Normal, Hard, Hardcore }

public sealed class EnemySpawner : MonoBehaviour
{
    [Header("Cantidad")]
    [SerializeField] private int initialEnemies = 3;

    [Header("Dificultad Global")]
    [SerializeField] private AIDifficulty difficulty = AIDifficulty.Normal;

    [Header("Spawn")]
    [SerializeField] private float tileSize = 1f;
    [SerializeField] private Grid sceneGrid;
    [SerializeField] private Tilemap floorTilemap;
    [SerializeField] private Tilemap wallTilemap;
    [SerializeField] private Tilemap obstacleTilemap;
    [SerializeField] private float spawnCheckRadius = 0.28f;
    [SerializeField] private bool autoSpawnRadiusFromTileSize = true;
    [SerializeField] private LayerMask blockingMask = ~0;
    [SerializeField] private int maxSpawnAttempts = 200;
    [SerializeField] private float minDistanceToPlayerTiles = 3f;

    [Header("Enemy Visuals")]
    [SerializeField] private Sprite enemigoFrente;
    [SerializeField] private Sprite enemigoAtras;
    [SerializeField] private Sprite enemigoDerecha;
    [SerializeField] private Sprite enemigoIzquierda;

    [Header("Enemy Movement Defaults")]
    [SerializeField] private float enemyMoveSpeed = 3.5f;
    [SerializeField] private float decisionInterval = 0.6f;

    [Header("Enemy Bombs Defaults")]
    [SerializeField] private bool enemiesPlaceBombs = true;
    [SerializeField] private float bombCheckInterval = 0.35f;
    [SerializeField] private float bombCooldownSeconds = 2.5f;
    [SerializeField] private float bombPlayerNearTiles = 2.25f;

    private Transform player;
    private bombermanScript bomberman;

    private readonly HashSet<Vector3Int> reservedCells = new HashSet<Vector3Int>();
    private readonly List<Enemy2D> activeEnemies = new List<Enemy2D>();
    private float trackingChance = 0.75f;
    private float bombDodgeChance = 0f;

    public void SetDifficulty(AIDifficulty diff)
    {
        difficulty = diff;
        switch (diff)
        {
            case AIDifficulty.Easy:
                ConfigureDifficulty(initialEnemies, 2.2f, 0.9f, 0.2f, false, 5.0f, 0.8f, 1.5f, 0f);
                break;
            case AIDifficulty.Normal:
                ConfigureDifficulty(initialEnemies, 3.2f, 0.5f, 0.65f, true, 3.0f, 0.4f, 2.25f, 0.5f);
                break;
            case AIDifficulty.Hard:
                ConfigureDifficulty(initialEnemies, 4.0f, 0.25f, 0.88f, true, 2.0f, 0.25f, 3.0f, 0.85f);
                break;
            case AIDifficulty.Hardcore:
                ConfigureDifficulty(initialEnemies, 4.8f, 0.1f, 1.0f, true, 1.2f, 0.15f, 4.0f, 1.0f);
                break;
        }
    }

    public void ConfigureDifficulty(
        int enemyCount, 
        float speed, 
        float decInterval, 
        float chaseChance, 
        bool bombs, 
        float cooldown, 
        float checkInterval, 
        float nearDist,
        float bombDodgeChance = 0f)
    {
        initialEnemies = enemyCount;
        enemyMoveSpeed = speed;
        decisionInterval = decInterval;
        trackingChance = chaseChance;
        enemiesPlaceBombs = bombs;
        bombCooldownSeconds = cooldown;
        bombCheckInterval = checkInterval;
        bombPlayerNearTiles = nearDist;
        this.bombDodgeChance = Mathf.Clamp01(bombDodgeChance);
    }

    public void StartSpawning()
    {
        reservedCells.Clear();
        for (int i = activeEnemies.Count - 1; i >= 0; i--)
        {
            if (activeEnemies[i] != null)
            {
                Destroy(activeEnemies[i].gameObject);
            }
        }
        activeEnemies.Clear();
        SpawnInitial();
    }

    public void Configure(
        Grid sceneGrid,
        Tilemap floorTilemap,
        Tilemap wallTilemap,
        Tilemap obstacleTilemap,
        float tileSize,
        LayerMask blockingMask,
        Sprite enemigoFrente,
        Sprite enemigoAtras,
        Sprite enemigoDerecha,
        Sprite enemigoIzquierda)
    {
        if (sceneGrid != null) this.sceneGrid = sceneGrid;
        if (floorTilemap != null) this.floorTilemap = floorTilemap;
        if (wallTilemap != null) this.wallTilemap = wallTilemap;
        if (obstacleTilemap != null) this.obstacleTilemap = obstacleTilemap;
        if (tileSize > 0.0001f) this.tileSize = tileSize;
        this.blockingMask = blockingMask;

        if (enemigoFrente != null) this.enemigoFrente = enemigoFrente;
        if (enemigoAtras != null) this.enemigoAtras = enemigoAtras;
        if (enemigoDerecha != null) this.enemigoDerecha = enemigoDerecha;
        if (enemigoIzquierda != null) this.enemigoIzquierda = enemigoIzquierda;
    }

    public void SetInitialEnemies(int count)
    {
        initialEnemies = Mathf.Max(0, count);
    }

    public void SetMovement(float moveSpeed, float decisionInterval)
    {
        if (moveSpeed > 0.0001f) enemyMoveSpeed = moveSpeed;
        if (decisionInterval > 0.0001f) this.decisionInterval = decisionInterval;
    }

    private void Awake()
    {
        if (sceneGrid == null)
        {
            sceneGrid = FindFirstObjectByType<Grid>();
        }

        if (floorTilemap == null)
        {
            GameObject go = GameObject.Find("TilemapPiso");
            if (go != null) floorTilemap = go.GetComponent<Tilemap>();
            if (floorTilemap == null) floorTilemap = FindFirstObjectByType<Tilemap>();
        }

        if (wallTilemap == null)
        {
            GameObject go = GameObject.Find("TilemapPared");
            if (go != null) wallTilemap = go.GetComponent<Tilemap>();
        }

        if (obstacleTilemap == null)
        {
            GameObject go = GameObject.Find("TilemapObstaculo");
            if (go != null) obstacleTilemap = go.GetComponent<Tilemap>();
        }

        GameObject p = GameObject.Find("Player");
        if (p != null)
        {
            player = p.transform;
            bomberman = p.GetComponent<bombermanScript>();
        }

        if (bomberman == null) bomberman = FindFirstObjectByType<bombermanScript>();
        if (bomberman != null && player == null) player = bomberman.transform;

        AutoAssignEnemySprites();

        if (autoSpawnRadiusFromTileSize)
        {
            spawnCheckRadius = Mathf.Max(0.05f, tileSize * 0.28f);
        }
    }

    private void Start()
    {
        // Se aplica la configuración basada en la dificultad actual al iniciar
        SetDifficulty(difficulty);
    }

    private void SpawnInitial()
    {
        int count = Mathf.Max(0, initialEnemies);
        for (int i = 0; i < count; i++)
        {
            TrySpawnOne(i);
        }
    }

    private bool TrySpawnOne(int index)
    {
        if (!TryFindSpawnPosition(out Vector3Int cell, out Vector3 worldCenter))
        {
            return false;
        }

        GameObject enemy = new GameObject($"Enemy_{index}");
        enemy.transform.position = worldCenter;

        SpriteRenderer sr = enemy.AddComponent<SpriteRenderer>();
        sr.sprite = enemigoFrente;
        sr.sortingOrder = 15;

        FitSpriteToTile(sr, tileSize);
        CenterTransformOnTile(enemy.transform, sr, worldCenter);

        CircleCollider2D col = enemy.AddComponent<CircleCollider2D>();
        col.radius = spawnCheckRadius;
        col.isTrigger = false;

        Enemy2D controller = enemy.AddComponent<Enemy2D>();
        controller.Init(
            sr,
            sceneGrid,
            tileSize,
            enemyMoveSpeed,
            decisionInterval,
            blockingMask,
            enemigoFrente,
            enemigoAtras,
            enemigoDerecha,
            enemigoIzquierda,
            player,
            bomberman,
            enemiesPlaceBombs,
            bombCheckInterval,
            bombCooldownSeconds,
            bombPlayerNearTiles,
            trackingChance,
            difficulty,
            bombDodgeChance);

        reservedCells.Add(cell);
        activeEnemies.Add(controller);

        return true;
    }

    public void CheckExplosionHits(List<Vector3Int> explosionCells)
    {
        for (int i = activeEnemies.Count - 1; i >= 0; i--)
        {
            Enemy2D enemy = activeEnemies[i];
            if (enemy == null)
            {
                activeEnemies.RemoveAt(i);
                continue;
            }

            Vector3Int enemyCell = enemy.GetCurrentCell();
            if (explosionCells.Contains(enemyCell))
            {
                Destroy(enemy.gameObject);
                activeEnemies.RemoveAt(i);
                if (bomberman != null) bomberman.OnEnemyKilled();
            }
        }

        if (activeEnemies.Count == 0 && bomberman != null)
        {
            bomberman.OnAllEnemiesDefeated();
        }
    }

    private bool TryFindSpawnPosition(out Vector3Int cell, out Vector3 worldCenter)
    {
        cell = default;
        worldCenter = default;

        if (sceneGrid == null || floorTilemap == null) return false;

        BoundsInt bounds = floorTilemap.cellBounds;
        Vector3 playerPos = player != null ? player.position : new Vector3(float.NaN, float.NaN, 0f);

        for (int attempt = 0; attempt < Mathf.Max(1, maxSpawnAttempts); attempt++)
        {
            int x = Random.Range(bounds.xMin, bounds.xMax);
            int y = Random.Range(bounds.yMin, bounds.yMax);
            Vector3Int candidateCell = new Vector3Int(x, y, 0);

            if (!floorTilemap.HasTile(candidateCell)) continue;
            if (reservedCells.Contains(candidateCell)) continue;
            if (wallTilemap != null && wallTilemap.HasTile(candidateCell)) continue;
            if (obstacleTilemap != null && obstacleTilemap.HasTile(candidateCell)) continue;

            Vector3 candidate = CellCenterWorld(sceneGrid, candidateCell);

            if (player != null)
            {
                float minDist = Mathf.Max(0f, minDistanceToPlayerTiles) * Mathf.Max(0.0001f, tileSize);
                if ((candidate - playerPos).sqrMagnitude < (minDist * minDist)) continue;
            }

            if (IsBlocked(candidate)) continue;

            cell = candidateCell;
            worldCenter = candidate;
            return true;
        }

        return false;
    }

    private bool IsBlocked(Vector3 worldPos)
    {
        Collider2D[] hits = Physics2D.OverlapCircleAll(worldPos, spawnCheckRadius, blockingMask);
        for (int i = 0; i < hits.Length; i++)
        {
            Collider2D hit = hits[i];
            if (hit == null || hit.isTrigger) continue;
            return true;
        }
        return false;
    }

    private static void FitSpriteToTile(SpriteRenderer renderer, float tileSizeValue)
    {
        if (renderer == null || renderer.sprite == null) return;
        Bounds b = renderer.sprite.bounds;
        float maxSide = Mathf.Max(0.0001f, Mathf.Max(b.size.x, b.size.y));
        float uniformScale = (tileSizeValue / maxSide) * 0.95f;
        renderer.transform.localScale = new Vector3(uniformScale, uniformScale, 1f);
    }

    private static void CenterTransformOnTile(Transform t, SpriteRenderer sr, Vector3 tileCenterWorld)
    {
        if (t == null || sr == null || sr.sprite == null) return;
        Vector3 localCenter = sr.sprite.bounds.center;
        Vector3 scaledOffset = Vector3.Scale(localCenter, t.localScale);
        t.position = tileCenterWorld - scaledOffset;
    }

    private static Vector3 CellCenterWorld(Grid grid, Vector3Int cell)
    {
        Vector3 origin = grid.CellToWorld(cell);
        Vector3 size = grid.cellSize;
        return origin + new Vector3(size.x * 0.5f, size.y * 0.5f, 0f);
    }

    private void AutoAssignEnemySprites()
    {
#if UNITY_EDITOR
        if (enemigoFrente == null) enemigoFrente = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/enemigo frente.png");
        if (enemigoAtras == null) enemigoAtras = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/enemigo atras.png");
        if (enemigoDerecha == null) enemigoDerecha = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/enemigo derecha.png");
        if (enemigoIzquierda == null) enemigoIzquierda = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/enemigo izquierda.png");
#endif
    }
}

public sealed class Enemy2D : MonoBehaviour
{
    private SpriteRenderer sr;
    private Grid grid;
    private float tileSize;
    private float moveSpeed;
    private float decisionInterval;
    private LayerMask blockingMask;

    private Collider2D[] ownColliders;
    private Vector3 visualOffsetWorld;
    private Vector3Int currentCell;
    private Vector3Int targetCell;
    private Vector3 targetWorld;
    private bool hasTarget;

    private Sprite frente;
    private Sprite atras;
    private Sprite derecha;
    private Sprite izquierda;

    private Vector2 currentDir;
    private float decisionTimer;

    private Transform player;
    private bombermanScript bomberman;
    private bool canPlaceBombs;
    private float bombCheckInterval;
    private float bombCooldownSeconds;
    private float bombPlayerNearTiles;
    private float bombCheckTimer;
    private float nextBombTime;
    private float trackingChance;
    private AIDifficulty difficulty;
    private float bombDodgeChance;

    private Vector3 lastPlayerPos;
    private Vector3 visualBaseLocalPosition;
    private bool jumping;
    private Coroutine jumpRoutine;

    public void Init(
        SpriteRenderer sr,
        Grid grid,
        float tileSize,
        float moveSpeed,
        float decisionInterval,
        LayerMask blockingMask,
        Sprite frente,
        Sprite atras,
        Sprite derecha,
        Sprite izquierda,
        Transform player,
        bombermanScript bomberman,
        bool canPlaceBombs,
        float bombCheckInterval,
        float bombCooldownSeconds,
        float bombPlayerNearTiles,
        float trackingChance,
        AIDifficulty difficulty,
        float bombDodgeChance = 0f)
    {
        this.sr = sr;
        this.grid = grid;
        this.tileSize = tileSize;
        this.moveSpeed = moveSpeed;
        this.decisionInterval = decisionInterval;
        this.blockingMask = blockingMask;
        this.frente = frente;
        this.atras = atras;
        this.derecha = derecha;
        this.izquierda = izquierda;

        this.player = player;
        this.bomberman = bomberman;
        this.canPlaceBombs = canPlaceBombs;
        this.bombCheckInterval = bombCheckInterval;
        this.bombCooldownSeconds = bombCooldownSeconds;
        this.bombPlayerNearTiles = bombPlayerNearTiles;
        this.trackingChance = trackingChance;
        this.difficulty = difficulty;
        this.bombDodgeChance = Mathf.Clamp01(bombDodgeChance);

        bombCheckTimer = Random.Range(0f, Mathf.Max(0.01f, bombCheckInterval));
        nextBombTime = Time.time + Random.Range(0f, Mathf.Max(0.25f, bombCooldownSeconds));

        ownColliders = GetComponentsInChildren<Collider2D>();
        if (player != null) lastPlayerPos = player.position;

        CacheVisualOffset();
        if (sr != null) visualBaseLocalPosition = sr.transform.localPosition;
        SnapToNearestCell();
        PickNewDirection();
    }

    public Vector3Int GetCurrentCell()
    {
        if (grid != null)
        {
            return grid.WorldToCell(transform.position + visualOffsetWorld);
        }
        return currentCell;
    }

    private void CacheVisualOffset()
    {
        if (sr == null || sr.sprite == null)
        {
            visualOffsetWorld = Vector3.zero;
            return;
        }

        Vector3 localCenter = sr.sprite.bounds.center;
        visualOffsetWorld = Vector3.Scale(localCenter, transform.localScale);
    }

    private void SnapToNearestCell()
    {
        if (grid == null) return;

        currentCell = grid.WorldToCell(transform.position + visualOffsetWorld);
        Vector3 center = GetCellCenterWorld(currentCell);
        transform.position = center - visualOffsetWorld;
        hasTarget = false;
    }

    private void Update()
    {
        if (grid == null) return;

        TryEnemyBomb();

        if (!hasTarget)
        {
            PickNewDirection();
            if (!hasTarget) return;
        }

        float step = Mathf.Max(0.01f, moveSpeed) * Time.deltaTime;
        transform.position = Vector3.MoveTowards(transform.position, targetWorld, step);

        if ((transform.position - targetWorld).sqrMagnitude <= 0.000001f)
        {
            transform.position = targetWorld;
            currentCell = targetCell;
            hasTarget = false;
            PickNextTargetPreferStraight();
        }

        if (player != null) lastPlayerPos = player.position;
    }

    private void TryEnemyBomb()
    {
        if (!canPlaceBombs || bomberman == null || player == null) return;

        bombCheckTimer += Time.deltaTime;
        if (bombCheckTimer < Mathf.Max(0.05f, bombCheckInterval)) return;
        bombCheckTimer = 0f;

        if (Time.time < nextBombTime) return;

        Vector3 enemyCenter = transform.position + visualOffsetWorld;
        Vector3 playerPos = player.position;
        playerPos.z = enemyCenter.z;

        float nearDist = Mathf.Max(0.25f, bombPlayerNearTiles) * Mathf.Max(0.0001f, tileSize);
        Vector3 delta = playerPos - enemyCenter;
        
        if (delta.sqrMagnitude > (nearDist * nearDist)) return;

        // Comprobación de seguridad: No poner bomba si no hay salida en dificultades Normal, Hard, Hardcore
        if (difficulty >= AIDifficulty.Normal && !HasEscapeRoute(enemyCenter))
        {
            return;
        }

        float dist = delta.magnitude;
        if (dist > 0.0001f)
        {
            RaycastHit2D hit = Physics2D.Raycast(enemyCenter, delta / dist, dist, blockingMask);
            if (hit.collider != null
                && !hit.collider.isTrigger
                && !IsOwnCollider(hit.collider)
                && !IsPlayerCollider(hit.collider))
            {
                return;
            }
        }

        bool placed = bomberman.TryPlaceBombAtWorld(enemyCenter, isEnemyBomb: true);
        if (placed)
        {
            nextBombTime = Time.time + Mathf.Max(0.25f, bombCooldownSeconds);
        }
        else
        {
            nextBombTime = Time.time + Mathf.Max(0.25f, bombCooldownSeconds * 0.5f);
        }
    }

    private bool HasEscapeRoute(Vector3 center)
    {
        Vector2[] dirs = new[] { Vector2.up, Vector2.down, Vector2.left, Vector2.right };
        int openPaths = 0;
        for (int i = 0; i < dirs.Length; i++)
        {
            Vector3 targetPos = center + new Vector3(dirs[i].x, dirs[i].y, 0f) * tileSize;
            if (CanMoveTo(targetPos)) openPaths++;
        }
        return openPaths >= 1;
    }

    private void PickNewDirection()
    {
        currentCell = grid.WorldToCell(transform.position + visualOffsetWorld);
        Vector3 center = GetCellCenterWorld(currentCell);
        transform.position = center - visualOffsetWorld;
        PickNextTargetPreferStraight();
    }

    private void PickNextTargetPreferStraight()
    {
        decisionTimer += Time.deltaTime;
        bool allowTurn = decisionTimer >= Mathf.Max(0.0001f, decisionInterval);
        if (allowTurn) decisionTimer = 0f;

        // Evasion de Bombas: solo si la probabilidad de esquivar es > 0 y sale el dado
        if (bombDodgeChance > 0f && bomberman != null && Random.value < bombDodgeChance)
        {
            List<Vector3> activeBombs = bomberman.GetActiveBombPositions();
            int blastRange = bomberman.GetExplosionRange();

            if (IsPositionInBombDangerZone(transform.position + visualOffsetWorld, activeBombs, blastRange))
            {
                // Forzar ruta de escape inmediatamente
                Vector2[] escapeDirs = new[] { Vector2.up, Vector2.down, Vector2.left, Vector2.right };
                System.Array.Sort(escapeDirs, (a, b) =>
                {
                    Vector3 posA = transform.position + new Vector3(a.x, a.y, 0f) * tileSize;
                    Vector3 posB = transform.position + new Vector3(b.x, b.y, 0f) * tileSize;
                    bool dangerA = IsPositionInBombDangerZone(posA, activeBombs, blastRange);
                    bool dangerB = IsPositionInBombDangerZone(posB, activeBombs, blastRange);
                    return dangerA.CompareTo(dangerB);
                });

                for (int i = 0; i < escapeDirs.Length; i++)
                {
                    if (TrySetTargetFromDir(escapeDirs[i])) return;
                }
            }
        }

        if (!allowTurn && currentDir.sqrMagnitude > 0.5f)
        {
            if (TrySetTargetFromDir(currentDir)) return;
        }

        Vector2[] dirs = new[] { Vector2.up, Vector2.down, Vector2.left, Vector2.right };
        
        if (player != null && Random.value < trackingChance)
        {
            Vector3 targetSearchPos = player.position;

            // En Hardcore, predecir posición futura del jugador según su vector de movimiento
            if (difficulty == AIDifficulty.Hardcore)
            {
                Vector3 playerVel = (player.position - lastPlayerPos) / Mathf.Max(0.001f, Time.deltaTime);
                targetSearchPos += playerVel * 0.4f; // Predicción adelantada
            }

            System.Array.Sort(dirs, (a, b) => 
            {
                Vector3 posA = transform.position + new Vector3(a.x, a.y, 0f) * tileSize;
                Vector3 posB = transform.position + new Vector3(b.x, b.y, 0f) * tileSize;
                float distA = (targetSearchPos - posA).sqrMagnitude;
                float distB = (targetSearchPos - posB).sqrMagnitude;
                return distA.CompareTo(distB);
            });
        }
        else
        {
            Shuffle(dirs);
        }

        for (int i = 0; i < dirs.Length; i++)
        {
            if (TrySetTargetFromDir(dirs[i])) return;
        }

        currentDir = Vector2.zero;
        hasTarget = false;

        // Si no hay ninguna salida normal, el enemigo puede saltar un obstaculo
        // destructible. En Facil tambien intenta abrirse paso con una bomba.
        if (difficulty == AIDifficulty.Easy)
        {
            TryPlaceEmergencyBomb();
        }
        TryJumpOverObstacle();
    }

    private void TryPlaceEmergencyBomb()
    {
        if (bomberman == null || Time.time < nextBombTime) return;
        bool placed = bomberman.TryPlaceBombAtWorld(transform.position + visualOffsetWorld, isEnemyBomb: true);
        nextBombTime = Time.time + (placed ? Mathf.Max(0.5f, bombCooldownSeconds) : 0.5f);
    }

    private void TryJumpOverObstacle()
    {
        if (jumping || grid == null) return;

        Vector2[] dirs = { Vector2.up, Vector2.down, Vector2.left, Vector2.right };
        Shuffle(dirs);
        for (int i = 0; i < dirs.Length; i++)
        {
            Vector3Int obstacleCell = currentCell + new Vector3Int((int)dirs[i].x, (int)dirs[i].y, 0);
            Vector3Int landingCell = currentCell + new Vector3Int((int)dirs[i].x * 2, (int)dirs[i].y * 2, 0);
            Vector3 obstacleWorld = GetCellCenterWorld(obstacleCell);
            Vector3 landingWorld = GetCellCenterWorld(landingCell) - visualOffsetWorld;

            if (!IsObstacleCell(obstacleWorld) || !CanMoveTo(landingWorld)) continue;

            currentDir = dirs[i];
            targetCell = landingCell;
            targetWorld = landingWorld;
            hasTarget = true;
            jumping = true;
            UpdateFacing(dirs[i]);
            jumpRoutine = StartCoroutine(JumpVisualRoutine(dirs[i]));
            return;
        }
    }

    private bool IsObstacleCell(Vector3 worldPos)
    {
        Collider2D[] hits = Physics2D.OverlapBoxAll(worldPos, new Vector2(tileSize * 0.7f, tileSize * 0.7f), 0f, blockingMask);
        for (int i = 0; i < hits.Length; i++)
        {
            Collider2D hit = hits[i];
            if (hit == null || hit.isTrigger || IsOwnCollider(hit)) continue;
            string n = hit.transform.name.ToLowerInvariant();
            if (n.Contains("obstaculo") || n.Contains("obstacle")) return true;
        }
        return false;
    }

    private IEnumerator JumpVisualRoutine(Vector2 dir)
    {
        float duration = Mathf.Clamp((tileSize * 2f) / Mathf.Max(0.1f, moveSpeed), 0.28f, 0.55f);
        float elapsed = 0f;
        while (elapsed < duration && sr != null)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float arc = Mathf.Sin(t * Mathf.PI) * tileSize * 0.42f;
            float lean = Mathf.Sin(t * Mathf.PI) * (dir.x < 0f ? -12f : dir.x > 0f ? 12f : 0f);
            sr.transform.localPosition = visualBaseLocalPosition + Vector3.up * arc;
            sr.transform.localRotation = Quaternion.Euler(0f, 0f, lean);
            yield return null;
        }
        if (sr != null)
        {
            sr.transform.localPosition = visualBaseLocalPosition;
            sr.transform.localRotation = Quaternion.identity;
        }
        jumping = false;
        jumpRoutine = null;
    }

    private bool IsPositionInBombDangerZone(Vector3 pos, List<Vector3> bombs, int range)
    {
        if (bombs == null || bombs.Count == 0) return false;
        Vector3Int myCell = grid.WorldToCell(pos);

        for (int i = 0; i < bombs.Count; i++)
        {
            Vector3Int bombCell = grid.WorldToCell(bombs[i]);
            if (myCell == bombCell) return true;

            // Misma columna: comprobar si hay pared bloqueando entre bomba y enemigo
            if (myCell.x == bombCell.x)
            {
                int dist = Mathf.Abs(myCell.y - bombCell.y);
                if (dist <= range && !IsBlastBlockedBetween(bombCell, myCell, Vector3Int.up)) return true;
            }
            // Misma fila
            else if (myCell.y == bombCell.y)
            {
                int dist = Mathf.Abs(myCell.x - bombCell.x);
                if (dist <= range && !IsBlastBlockedBetween(bombCell, myCell, Vector3Int.right)) return true;
            }
        }
        return false;
    }

    // Devuelve true si hay un obstaculo indestructible (pared) entre origin y target en la direccion dada
    private bool IsBlastBlockedBetween(Vector3Int origin, Vector3Int target, Vector3Int axis)
    {
        if (grid == null) return false;
        int steps = Mathf.Abs((target - origin).x + (target - origin).y);
        Vector3Int step = axis * (int)Mathf.Sign((float)((target - origin).x + (target - origin).y));
        // Corregir: usar el eje correcto segun si diferencia es en X o en Y
        if (axis == Vector3Int.up || axis == Vector3Int.down)
            step = new Vector3Int(0, (int)Mathf.Sign((float)(target.y - origin.y)), 0);
        else
            step = new Vector3Int((int)Mathf.Sign((float)(target.x - origin.x)), 0, 0);

        for (int s = 1; s < steps; s++)
        {
            Vector3Int cell = origin + step * s;
            Vector3 worldPos = grid.CellToWorld(cell) + new Vector3(grid.cellSize.x * 0.5f, grid.cellSize.y * 0.5f, 0f);
            // Si hay colider no-trigger en esa celda (excepto el propio enemigo), el blast esta bloqueado
            Collider2D[] hits = Physics2D.OverlapBoxAll(worldPos, new Vector2(tileSize * 0.4f, tileSize * 0.4f), 0f, blockingMask);
            for (int h = 0; h < hits.Length; h++)
            {
                if (hits[h] == null || hits[h].isTrigger || IsOwnCollider(hits[h])) continue;
                return true;
            }
        }
        return false;
    }

    private bool TrySetTargetFromDir(Vector2 d)
    {
        Vector3Int nextCell = currentCell + new Vector3Int((int)d.x, (int)d.y, 0);
        Vector3 nextCenter = GetCellCenterWorld(nextCell);
        Vector3 nextWorldPos = nextCenter - visualOffsetWorld;

        if (!CanMoveTo(nextWorldPos)) return false;

        currentDir = d;
        targetCell = nextCell;
        targetWorld = nextWorldPos;
        hasTarget = true;
        UpdateFacing(d);
        return true;
    }

    private Vector3 GetCellCenterWorld(Vector3Int cell)
    {
        Vector3 origin = grid.CellToWorld(cell);
        Vector3 size = grid.cellSize;
        return origin + new Vector3(size.x * 0.5f, size.y * 0.5f, 0f);
    }

    private bool CanMoveTo(Vector3 worldPos)
    {
        float size = Mathf.Max(0.2f, tileSize * 0.62f);
        Collider2D[] hits = Physics2D.OverlapBoxAll(worldPos, new Vector2(size, size), 0f, blockingMask);

        for (int i = 0; i < hits.Length; i++)
        {
            Collider2D hit = hits[i];
            if (hit == null || hit.isTrigger || IsOwnCollider(hit)) continue;
            return false;
        }
        return true;
    }

    private bool IsOwnCollider(Collider2D hit)
    {
        if (ownColliders == null) return false;
        for (int i = 0; i < ownColliders.Length; i++)
        {
            if (ownColliders[i] == hit) return true;
        }
        return false;
    }

    private bool IsPlayerCollider(Collider2D col)
    {
        if (player == null || col == null) return false;
        return col.transform == player || col.transform.IsChildOf(player);
    }

    private void UpdateFacing(Vector2 dir)
    {
        if (sr == null) return;

        if (Mathf.Abs(dir.x) >= Mathf.Abs(dir.y))
        {
            if (dir.x > 0f)
            {
                if (derecha != null) sr.sprite = derecha;
                return;
            }

            if (izquierda != null) sr.sprite = izquierda;
            return;
        }

        if (dir.y > 0f)
        {
            if (atras != null) sr.sprite = atras;
            return;
        }

        if (frente != null) sr.sprite = frente;
    }

    private static void Shuffle(Vector2[] arr)
    {
        for (int i = 0; i < arr.Length; i++)
        {
            int j = Random.Range(i, arr.Length);
            (arr[i], arr[j]) = (arr[j], arr[i]);
        }
    }
}
