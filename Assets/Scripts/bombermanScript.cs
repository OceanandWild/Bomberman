using System.Collections;
using System.Collections.Generic;
using System;
using UnityEngine;
using UnityEngine.UI;
using UIElements = UnityEngine.UIElements; // alias: evita ambiguedad Button/Image con UnityEngine.UI
using UnityEngine.SceneManagement;
using UnityEngine.EventSystems;
using UnityEngine.Tilemaps;
#if UNITY_EDITOR
using UnityEditor;
#endif

public class bombermanScript : MonoBehaviour
{
    [Header("Sprites por direccion")]
    [SerializeField] private Sprite frente;
    [SerializeField] private Sprite atras;
    [SerializeField] private Sprite derecha;
    [SerializeField] private Sprite izquierda;

    [Header("Referencias")]
    [SerializeField] private SpriteRenderer sr;
    [SerializeField] private Grid sceneGrid;

    [Header("Movimiento")]
    [SerializeField] private float tileSize = 1f;
    [SerializeField] private float moveSpeed = 6f;
    [SerializeField] private LayerMask bloqueoMask = ~0;
    [SerializeField] private bool snapToGridOnStart = true;

    [Header("Ajustes visuales")]
    [SerializeField] private bool usarFlipParaDerecha = true;
    [SerializeField] private float playerVisualScale = 1.1f;
    // Tamano de la caja de colision del jugador como fraccion del tile.
    // 0.9 = casi el tile entero: el cuerpo se detiene justo en el borde del
    // muro (sin penetrarlo), y con el lane-assist de TryMove sigue siendo
    // facil entrar a pasillos de 1 tile.
    [SerializeField] private float collisionSizeMultiplier = 0.9f;

    [Header("Animacion de colocacion de bomba")]
    [SerializeField] private bool bombPlaceAnimation = true;
    // ~0.4s: alcanzar el bolsillo + sacar + llevar al piso + soltar, aun rapido.
    [SerializeField] private float bombPlaceAnimationSeconds = 0.42f;
    [SerializeField] private float bombPlaceDip = 0.10f;
    [SerializeField] private float bombPlaceLeanDegrees = 10f;
    [SerializeField] private float bombHandStartScale = 0.22f;
    [SerializeField] private float bombHandLift = 0.12f;
    [SerializeField] private float bombHandSideOffset = 0.18f;
    [Tooltip("Frames horneados del gesto de colocar bomba (0=neutral, 1=alcanza el bolsillo, 2=saca la bomba en la mano, 3=la lleva al piso, 4=neutral). Se cargan solos desde Sprites/BombPlaceFrames en runtime. Muestran el BRAZO animado de verdad (no solo rotar el sprite).")]
    [SerializeField] private Sprite[] bombPlaceFrames;
    [SerializeField] private Sprite[] bombPlaceFramesFrente;
    [SerializeField] private Sprite[] bombPlaceFramesAtras;
    private bool bombPlacePlaying; // durante el gesto no se pisa el sprite con walk/idle
    private Sprite bombPlacePrevSprite;  // sprite antes del gesto (para restaurar aun si se interrumpe)
    private bool bombPlacePrevFlip;
    private Coroutine bombPlaceAnimationRoutine;
    private Transform visualTransform;
    private Vector3 visualBaseLocalPosition;
    private Quaternion visualBaseLocalRotation;

    [Header("Caminata por frames (spritesheet)")]
    [Tooltip("Frames del ciclo de caminata mirando a la izquierda (walk_00..11.png). Si hay frames, se reproducen al caminar en horizontal. Si el array esta vacio, se cargan solos desde Assets/Sprites/WalkFrames en runtime.")]
    [SerializeField] private Sprite[] walkFrames;
    [Tooltip("Frames del ciclo de caminata mirando al frente (bajar en pantalla). Horneados por papel recortado (piernas con rodilla).")]
    [SerializeField] private Sprite[] walkFramesFrente;
    [Tooltip("Frames del ciclo de caminata de espaldas (subir en pantalla). Horneados por papel recortado.")]
    [SerializeField] private Sprite[] walkFramesAtras;
    [Tooltip("FPS del ciclo de caminata por frames")]
    [SerializeField] private float walkFrameFps = 12f;
    [Tooltip("Escala visual del personaje al caminar (los frames de caminata son mas altos/delgados que frente.png; ~1.3 equilibra el tamano sin sobrepasar el tile).")]
    [SerializeField] private float walkVisualScale = 1.35f;
    private float walkFrameClock;
    private bool walkFramesReady;
    private bool usingWalkFrames;
    private Sprite lastDirectionalSprite;
    private bool lastDirectionalFlip;

    [Header("Idle por frames (spritesheet)")]
    [Tooltip("Frames del ciclo idle mirando a la izquierda (idle_00..11.png). Si hay frames, se reproducen al quedarse quieto. Si el array esta vacio, se cargan solos desde Assets/Sprites/IdleFrames en runtime.")]
    [SerializeField] private Sprite[] idleFrames;
    [Tooltip("Frames del ciclo idle mirando al frente (idlef_00..11.png). Horneados por papel recortado (respiracion).")]
    [SerializeField] private Sprite[] idleFramesFrente;
    [Tooltip("Frames del ciclo idle de espaldas (idleb_00..11.png). Horneados por papel recortado (respiracion).")]
    [SerializeField] private Sprite[] idleFramesAtras;
    [Tooltip("FPS del ciclo de idle (24 frames = 4s a 6fps: respiracion completa + parpadeo horneado en los frames 18-19, cada 4s). El parpadeo asume ~6fps: si cambias el valor, el ritmo del parpadeo cambia igual.")]
    [SerializeField] private float idleFrameFps = 6f;
    private float idleFrameClock;
    private bool usingIdleFrames;
    private Vector2 facingDir = Vector2.down;

    [Header("Puerta")]
    [SerializeField] private Sprite puertaCerradaSprite;
    [SerializeField] private Sprite puertaAbiertaSprite;
    private Vector3Int doorCell;
    private GameObject doorGo;
    private SpriteRenderer doorRenderer;
    private bool isDoorOpen;
    private bool isDoorRevealed;
    private bool isGameWon;
    private GameObject difficultyUiGo; // UIDocument del selector de dificultad (UI Toolkit)
    private bool difficultyUiReady; // true solo si el panel UI Toolkit quedo montado

    private Sprite LoadSpriteFromFile(string fileName)
    {
        try
        {
            string fullPath = System.IO.Path.Combine(Application.dataPath, fileName);
            if (System.IO.File.Exists(fullPath))
            {
                byte[] bytes = System.IO.File.ReadAllBytes(fullPath);
                Texture2D tex = new Texture2D(2, 2);
                if (tex.LoadImage(bytes))
                {
                    // Bilinear para que el arte se vea suave, igual que los
                    // .meta de los PNG importados (filterMode: 1). El Point
                    // pixelaba los sprites al escalarlos a la celda.
                    tex.filterMode = FilterMode.Bilinear;
                    return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 16f);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogError("Error loading sprite " + fileName + ": " + ex.Message);
        }
        return null;
    }

    private void LoadRequiredSpritesRuntime()
    {
        if (frente == null) frente = LoadSpriteFromFile("frente.png");
        if (atras == null) atras = LoadSpriteFromFile("atras.png");
        if (derecha == null) derecha = LoadSpriteFromFile("derecha.png");
        if (izquierda == null) izquierda = LoadSpriteFromFile("izquierda.png");
        
        if (puertaCerradaSprite == null) puertaCerradaSprite = LoadSpriteFromFile("puertaCerrada.png");
        if (puertaAbiertaSprite == null) puertaAbiertaSprite = LoadSpriteFromFile("puertaAbierta.png");
        if (uiHeartSprite == null) uiHeartSprite = LoadSpriteFromFile("ui_heart.png");
        if (bombaSprite == null) bombaSprite = LoadSpriteFromFile("bomba.png");
        
        if (enemigoFrente == null) enemigoFrente = LoadSpriteFromFile("enemigo frente.png");
        if (enemigoAtras == null) enemigoAtras = LoadSpriteFromFile("enemigo atras.png");
        if (enemigoDerecha == null) enemigoDerecha = LoadSpriteFromFile("enemigo derecha.png");
        if (enemigoIzquierda == null) enemigoIzquierda = LoadSpriteFromFile("enemigo izquierda.png");
    }

    /// <summary>
    /// beam-reworked.png es el rayo definitivo de las explosiones (el reemplazo
    /// del spritesheet beam-new). Se carga desde disco en runtime y se extrae el
    /// rayo central vertical (346x1240 sobre el lienzo 1269x1240). Ese mismo
    /// sprite se rota/voltea para las 4 direcciones y formar la cruz.
    /// Al quedar beamHorizontalSprite == beamVerticalSprite se desactiva la
    /// animacion por frames del spritesheet antiguo (la explosion anima escala).
    /// </summary>
    private void ApplyReworkedBeam()
    {
        Sprite reworked = LoadReworkedBeamFromFile();
        if (reworked == null)
        {
            return;
        }

        beamHorizontalSprite = reworked;
        beamVerticalSprite = reworked;
        // El spritesheet beam-new queda fuera: sin frames por direccion.
        beamCenterFrames = null;
        beamHorizontalFrames = null;
        beamVerticalFrames = null;
        // Tambien fuera la referencia al sheet: asi el editor no vuelve a
        // rellenar los frames de beam-new en OnValidate (con SetDirty).
        beamSheetReference = null;
    }

    private Sprite LoadReworkedBeamFromFile()
    {
        try
        {
            string fullPath = System.IO.Path.Combine(Application.dataPath, "beam-reworked.png");
            if (!System.IO.File.Exists(fullPath))
            {
                return null;
            }

            byte[] bytes = System.IO.File.ReadAllBytes(fullPath);
            Texture2D full = new Texture2D(2, 2);
            if (!full.LoadImage(bytes))
            {
                return null;
            }

            full.filterMode = FilterMode.Point;
            full.wrapMode = TextureWrapMode.Clamp;

            // El rayo central vertical del lienzo 1269x1240 (rect del .meta):
            // beam-reworked_1 = x:467, y:0, 346x1240. Las piezas que rodean el
            // rayo (llamas y chispas) son decorativas y no forman parte del rayo.
            const int beamX = 467;
            const int beamY = 0;
            const int beamW = 346;
            const int beamH = 1240;

            int srcX = Mathf.Clamp(beamX, 0, full.width);
            int srcY = Mathf.Clamp(beamY, 0, full.height);
            int cropW = Mathf.Min(beamW, full.width - srcX);
            int cropH = Mathf.Min(beamH, full.height - srcY);
            if (cropW <= 0 || cropH <= 0)
            {
                return null;
            }

            // Bilinear: el rayo tiene gradientes suaves y se escala bastante
            // (de 1240px a ~2-3 tiles); Point lo dejaria aliased.
            Texture2D crop = new Texture2D(cropW, cropH, TextureFormat.RGBA32, false);
            crop.filterMode = FilterMode.Bilinear;
            crop.wrapMode = TextureWrapMode.Clamp;
            crop.SetPixels(full.GetPixels(srcX, srcY, cropW, cropH));
            crop.Apply();

            // PPU 100, igual que la importacion del .meta (spritePixelsToUnits).
            return Sprite.Create(crop, new Rect(0, 0, cropW, cropH), new Vector2(0.5f, 0.5f), 100f);
        }
        catch (Exception ex)
        {
            Debug.LogError("Error cargando beam-reworked.png: " + ex.Message);
            return null;
        }
    }

    private void Awake()
    {
        // Forzar escala visual (0.88f) y caja de colision (0.96f) para que el sprite y los pies del personaje
        // queden 100% contenidos dentro de la celda de piso y NUNCA solapen el marco de las paredes adyacentes.
        playerVisualScale = 0.88f;
        walkVisualScale = 0.88f;
        collisionSizeMultiplier = 0.96f;

        LoadRequiredSpritesRuntime();

        if (sr == null)
        {
            sr = GetComponentInChildren<SpriteRenderer>();
        }

        if (sr != null)
        {
            visualTransform = sr.transform;
            sr.transform.localPosition = Vector3.zero;
            visualBaseLocalPosition = Vector3.zero;
            visualBaseLocalRotation = visualTransform.localRotation;
        }

        TryAssignWalkFrames();

        ownColliders = GetComponentsInChildren<Collider2D>();
        if (sceneGrid == null)
        {
            sceneGrid = FindFirstObjectByType<Grid>();
        }

        CacheTilemaps();
        TryAutoAssignBombSpritesEditor();
        ApplyReworkedBeam();
        TryAutoAssignEnemySpritesEditor();

        TryAutoAssignUiSpritesEditor();
        InitLives();
        EnsureUi();
        RefreshLivesUi();

        SetTopLeftSpawn();
        RescueFromWall();

        if (sr != null && sr.sprite != null)
        {
            FitSpriteToTile(sr, tileSize * playerVisualScale);
        }

        ApplySprite(frente, false);
        facingDir = Vector2.down;

        if (endlessContinuePending)
        {
            endlessContinuePending = false;
            SetupEnemySpawnerOnly();
            ApplyEndlessLevelDifficulty();
            if (enemySpawner != null) enemySpawner.StartSpawning();
            Time.timeScale = 1f;
            return;
        }

        SetupEnemySpawner();
        Time.timeScale = difficultyUiReady ? 0f : 1f;
    }

    private void LateUpdate()
    {
        // Forzar escala visual clamped a 0.88f en LateUpdate para anular overrides de Inspector/animaciones
        if (sr != null && sr.sprite != null)
        {
            float visualScale = Mathf.Min(0.88f, (usingWalkFrames || usingIdleFrames) ? walkVisualScale : playerVisualScale);
            if (visualScale <= 0.001f) visualScale = 0.88f;
            FitSpriteToTile(sr, tileSize * visualScale);
        }
    }
    private float stuckTimer; // watchdog anti-atasco: tiempo sin avanzar pese al input
    [SerializeField] private KeyCode bombKey = KeyCode.Z;
    [SerializeField] private Sprite bombaSprite;
    [SerializeField] private Sprite beamSheetReference;
    [SerializeField] private Sprite beamHorizontalSprite;
    [SerializeField] private Sprite beamVerticalSprite;
    [SerializeField] private Sprite[] beamCenterFrames;
    [SerializeField] private Sprite[] beamHorizontalFrames;
    [SerializeField] private Sprite[] beamVerticalFrames;
    [SerializeField] private float bombFuseSeconds = 1.6f;
    [SerializeField] private float explosionDuration = 0.35f;
    [SerializeField] private float explosionAnimFps = 24f;
    [SerializeField] private float beamCenterOverlapHorizontal = 0.55f;
    [SerializeField] private float beamCenterOverlapVertical = 0.75f;
    [SerializeField] private Vector2 explosionCenterOffset = Vector2.zero;
    [SerializeField] private Vector2 centerSpriteLocalOffset = new Vector2(0f, 0.06f);
    [SerializeField] private Vector2 beamOffsetUp = new Vector2(0f, -0.06f);
    [SerializeField] private Vector2 beamOffsetDown = new Vector2(0f, 0.02f);
    [SerializeField] private Vector2 beamOffsetLeft = Vector2.zero;
    [SerializeField] private Vector2 beamOffsetRight = Vector2.zero;
    [SerializeField] private float verticalInwardNudge = 0.12f;
    [SerializeField] private float centerExtraUpNudge = 0.06f;
    [SerializeField] private float beamCenterOverlapUp = 0.9f;
    [SerializeField] private float beamCenterOverlapDown = 0.75f;
    [SerializeField] private int explosionRange = 2;
    [SerializeField] private int maxActiveBombs = 1;
    [SerializeField] private float minVisibleCutRay = 0.2f;
    [SerializeField] private float bombScaleMultiplier = 2f;
    [SerializeField] private float bombSizeWorldUnits = 0f;
    [SerializeField] private LayerMask explosionStopMask = ~0;
    [SerializeField] private int bombSortingOrder = 20;
    [SerializeField] private int explosionSortingOrder = 30;

    [Header("Enemigos")]
    [SerializeField] private bool spawnEnemies = true;
    [SerializeField] private LayerMask enemyBlockingMask = ~0;
    [SerializeField] private Sprite enemigoFrente;
    [SerializeField] private Sprite enemigoAtras;
    [SerializeField] private Sprite enemigoDerecha;
    [SerializeField] private Sprite enemigoIzquierda;

    [Header("Vidas / UI")]
    [SerializeField] private int startingLives = 3;
    [SerializeField] private float hitOverlayPauseSeconds = 1.5f;
    [SerializeField] private float minusOneSlideSeconds = 0.45f;
    [SerializeField] private float minusOneVisibleSeconds = 2f;
    [SerializeField] private float gameOverSlideSeconds = 0.6f;
    [SerializeField] private Sprite uiHeartSprite;

    private Collider2D[] ownColliders;
    // Colliders de las bombas propias: CanMoveTo los ignora para que el jugador
    // pueda alejarse de la celda donde dejó la bomba sin quedar atrapado.
    private readonly List<Collider2D> ownBombColliders = new List<Collider2D>();
    private readonly List<GameObject> activeBombs = new List<GameObject>();

    private bool warnedMissingSprites;


    private Tilemap floorTilemap;
    private Tilemap wallTilemap;
    private Tilemap obstacleTilemap;

    private TileBase cachedFloorTile;

    private EnemySpawner enemySpawner;

    private int lives;
    private bool isGameOver;
    private bool isHitOverlayActive;

    private Canvas uiCanvas;
    private Image hitOverlay;
    private Text livesText;
    private readonly List<Image> heartImages = new List<Image>(3);
    private Text minusOneText;

    // Estadísticas de nivel
    private int playerBombsPlaced = 0;
    private int totalEnemiesKilled = 0;
    private float levelStartTime = 0f;

    private RectTransform gameOverRoot;
    private Text gameOverTitle;
    private Button restartButton;
    private Text restartButtonText;
    private Button menuButton;
    private Text menuButtonText;

    private void Reset()
    {
        sr = GetComponentInChildren<SpriteRenderer>();
        ownColliders = GetComponentsInChildren<Collider2D>();
        TryAutoAssignBombSpritesEditor();
    }

    private void InitLives()
    {
        lives = Mathf.Clamp(startingLives, 1, 99);
        isGameOver = false;
        isHitOverlayActive = false;
        playerBombsPlaced = 0;
        totalEnemiesKilled = 0;
        levelStartTime = Time.time;
    }

    public void OnEnemyKilled()
    {
        totalEnemiesKilled++;
    }

    private void TryAutoAssignUiSpritesEditor()
    {
#if UNITY_EDITOR
        if (uiHeartSprite == null)
        {
            uiHeartSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/ui_heart.png");
        }
        if (puertaCerradaSprite == null)
        {
            puertaCerradaSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/puertaCerrada.png");
        }
        if (puertaAbiertaSprite == null)
        {
            puertaAbiertaSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/puertaAbierta.png");
        }
#endif
    }

    private void EnsureUi()
    {
        if (uiCanvas != null)
        {
            return;
        }

        if (EventSystem.current == null)
        {
            GameObject es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<StandaloneInputModule>();
        }

        GameObject canvasGo = new GameObject("BombermanUI");
        uiCanvas = canvasGo.AddComponent<Canvas>();
        uiCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvasGo.AddComponent<CanvasScaler>();
        canvasGo.AddComponent<GraphicRaycaster>();

        // Hit overlay
        GameObject overlayGo = new GameObject("HitOverlay");
        overlayGo.transform.SetParent(canvasGo.transform, false);
        hitOverlay = overlayGo.AddComponent<Image>();
        hitOverlay.color = new Color(0f, 0f, 0f, 0f);
        RectTransform overlayRt = overlayGo.GetComponent<RectTransform>();
        overlayRt.anchorMin = Vector2.zero;
        overlayRt.anchorMax = Vector2.one;
        overlayRt.offsetMin = Vector2.zero;
        overlayRt.offsetMax = Vector2.zero;

        // Lives text
        GameObject textGo = new GameObject("LivesText");
        textGo.transform.SetParent(overlayGo.transform, false);
        livesText = textGo.AddComponent<Text>();
        livesText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        livesText.alignment = TextAnchor.MiddleCenter;
        livesText.fontSize = 42;
        livesText.color = Color.white;
        RectTransform textRt = textGo.GetComponent<RectTransform>();
        textRt.anchorMin = new Vector2(0.1f, 0.55f);
        textRt.anchorMax = new Vector2(0.9f, 0.78f);
        textRt.offsetMin = Vector2.zero;
        textRt.offsetMax = Vector2.zero;

        // Hearts row
        GameObject heartsGo = new GameObject("Hearts");
        heartsGo.transform.SetParent(overlayGo.transform, false);
        RectTransform heartsRt = heartsGo.AddComponent<RectTransform>();
        heartsRt.anchorMin = new Vector2(0.5f, 0.18f);
        heartsRt.anchorMax = new Vector2(0.5f, 0.18f);
        heartsRt.pivot = new Vector2(0.5f, 0.5f);
        heartsRt.anchoredPosition = Vector2.zero;
        HorizontalLayoutGroup hlg = heartsGo.AddComponent<HorizontalLayoutGroup>();
        hlg.childAlignment = TextAnchor.MiddleCenter;
        hlg.spacing = 10f;
        hlg.childControlWidth = false;
        hlg.childControlHeight = false;
        hlg.childForceExpandWidth = false;
        hlg.childForceExpandHeight = false;

        ContentSizeFitter heartsFitter = heartsGo.AddComponent<ContentSizeFitter>();
        heartsFitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        heartsFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        heartImages.Clear();
        for (int i = 0; i < 3; i++)
        {
            GameObject heartGo = new GameObject($"Heart_{i}");
            heartGo.transform.SetParent(heartsGo.transform, false);
            Image heart = heartGo.AddComponent<Image>();
            heart.sprite = uiHeartSprite;
            heart.color = Color.white;
            heart.preserveAspect = true;
            RectTransform hr = heartGo.GetComponent<RectTransform>();
            hr.sizeDelta = new Vector2(52f, 52f);
            LayoutElement le = heartGo.AddComponent<LayoutElement>();
            le.preferredWidth = 52f;
            le.preferredHeight = 52f;
            heartImages.Add(heart);
        }

        // -1 animated text
        GameObject minusGo = new GameObject("MinusOne");
        minusGo.transform.SetParent(overlayGo.transform, false);
        minusOneText = minusGo.AddComponent<Text>();
        minusOneText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        minusOneText.alignment = TextAnchor.MiddleLeft;
        minusOneText.fontSize = 52;
        minusOneText.color = new Color(1f, 0.25f, 0.25f, 0f);
        minusOneText.text = "-1";
        Shadow minusShadow = minusGo.AddComponent<Shadow>();
        minusShadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
        minusShadow.effectDistance = new Vector2(2f, -2f);
        RectTransform minusRt = minusGo.GetComponent<RectTransform>();
        minusRt.anchorMin = new Vector2(0.5f, 0.28f);
        minusRt.anchorMax = new Vector2(0.5f, 0.28f);
        minusRt.anchoredPosition = new Vector2(0f, 0f);
        minusRt.sizeDelta = new Vector2(160f, 60f);

        hitOverlay.gameObject.SetActive(false);

        // Game Over UI (initially hidden)
        GameObject goRoot = new GameObject("GameOverRoot");
        goRoot.transform.SetParent(canvasGo.transform, false);
        gameOverRoot = goRoot.AddComponent<RectTransform>();
        gameOverRoot.anchorMin = Vector2.zero;
        gameOverRoot.anchorMax = Vector2.one;
        gameOverRoot.offsetMin = Vector2.zero;
        gameOverRoot.offsetMax = Vector2.zero;

        Image goBg = goRoot.AddComponent<Image>();
        goBg.color = new Color(0f, 0f, 0f, 0f);
        goBg.raycastTarget = true;

        GameObject goTitle = new GameObject("GameOverTitle");
        goTitle.transform.SetParent(goRoot.transform, false);
        gameOverTitle = goTitle.AddComponent<Text>();
        gameOverTitle.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        gameOverTitle.alignment = TextAnchor.MiddleCenter;
        gameOverTitle.fontSize = 72;
        gameOverTitle.color = Color.white;
        gameOverTitle.text = "Perdiste";
        gameOverTitle.raycastTarget = false;
        RectTransform titleRt = goTitle.GetComponent<RectTransform>();
        titleRt.anchorMin = new Vector2(0.5f, 0.78f);
        titleRt.anchorMax = new Vector2(0.5f, 0.78f);
        titleRt.pivot = new Vector2(0.5f, 0.5f);
        titleRt.sizeDelta = new Vector2(900f, 120f);
        titleRt.anchoredPosition = new Vector2(0f, 500f);

        Shadow titleShadow = goTitle.AddComponent<Shadow>();
        titleShadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
        titleShadow.effectDistance = new Vector2(3f, -3f);

        GameObject btnGo = new GameObject("RestartButton");
        btnGo.transform.SetParent(goRoot.transform, false);
        Image btnImg = btnGo.AddComponent<Image>();
        btnImg.color = new Color(1f, 1f, 1f, 0.12f);
        restartButton = btnGo.AddComponent<Button>();
        restartButton.targetGraphic = btnImg;
        restartButton.onClick.AddListener(RestartScene);

        RectTransform btnRt = btnGo.GetComponent<RectTransform>();
        btnRt.anchorMin = new Vector2(0.5f, 0.28f);
        btnRt.anchorMax = new Vector2(0.5f, 0.28f);
        btnRt.pivot = new Vector2(0.5f, 0.5f);
        btnRt.sizeDelta = new Vector2(360f, 72f);
        btnRt.anchoredPosition = new Vector2(0f, 400f);

        GameObject btnTextGo = new GameObject("Text");
        btnTextGo.transform.SetParent(btnGo.transform, false);
        restartButtonText = btnTextGo.AddComponent<Text>();
        restartButtonText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        restartButtonText.alignment = TextAnchor.MiddleCenter;
        restartButtonText.fontSize = 30;
        restartButtonText.color = Color.white;
        restartButtonText.text = "Reiniciar";
        restartButtonText.raycastTarget = false;
        Shadow btnTextShadow = btnTextGo.AddComponent<Shadow>();
        btnTextShadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
        btnTextShadow.effectDistance = new Vector2(2f, -2f);
        RectTransform btnTextRt = btnTextGo.GetComponent<RectTransform>();
        btnTextRt.anchorMin = Vector2.zero;
        btnTextRt.anchorMax = Vector2.one;
        btnTextRt.offsetMin = Vector2.zero;
        btnTextRt.offsetMax = Vector2.zero;

        // Boton Volver al Menu
        GameObject menuBtnGo = new GameObject("MenuButton");
        menuBtnGo.transform.SetParent(goRoot.transform, false);
        Image menuBtnImg = menuBtnGo.AddComponent<Image>();
        menuBtnImg.color = new Color(0.15f, 0.15f, 0.3f, 0.85f);
        menuButton = menuBtnGo.AddComponent<Button>();
        menuButton.targetGraphic = menuBtnImg;
        menuButton.onClick.AddListener(GoToMenu);
        RectTransform menuBtnRt = menuBtnGo.GetComponent<RectTransform>();
        menuBtnRt.anchorMin = new Vector2(0.5f, 0.28f);
        menuBtnRt.anchorMax = new Vector2(0.5f, 0.28f);
        menuBtnRt.pivot = new Vector2(0.5f, 0.5f);
        menuBtnRt.sizeDelta = new Vector2(280f, 56f);
        menuBtnRt.anchoredPosition = new Vector2(0f, 400f);

        GameObject menuBtnTextGo = new GameObject("Text");
        menuBtnTextGo.transform.SetParent(menuBtnGo.transform, false);
        menuButtonText = menuBtnTextGo.AddComponent<Text>();
        menuButtonText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        menuButtonText.alignment = TextAnchor.MiddleCenter;
        menuButtonText.fontSize = 22;
        menuButtonText.color = new Color(0.8f, 0.85f, 1f, 1f);
        menuButtonText.text = "Volver al Menú";
        menuButtonText.raycastTarget = false;
        Shadow menuBtnShadow = menuBtnTextGo.AddComponent<Shadow>();
        menuBtnShadow.effectColor = new Color(0f, 0f, 0.2f, 0.8f);
        menuBtnShadow.effectDistance = new Vector2(1f, -1f);
        RectTransform menuBtnTextRt = menuBtnTextGo.GetComponent<RectTransform>();
        menuBtnTextRt.anchorMin = Vector2.zero;
        menuBtnTextRt.anchorMax = Vector2.one;
        menuBtnTextRt.offsetMin = Vector2.zero;
        menuBtnTextRt.offsetMax = Vector2.zero;

        // Keep GO hidden initially
        gameOverRoot.gameObject.SetActive(false);

        // HUD de vidas con UI Toolkit (reemplaza text/corazones/-1/overlay uGUI)
        CreateLivesHudUiToolkit();
        if (livesHudReady)
        {
            if (livesText != null) livesText.gameObject.SetActive(false);
            if (minusOneText != null) minusOneText.gameObject.SetActive(false);
            foreach (Image heart in heartImages)
            {
                if (heart != null) heart.gameObject.SetActive(false);
            }
            if (hitOverlay != null) hitOverlay.gameObject.SetActive(false);
        }

        // Pantalla de selección de dificultad al inicio (UI Toolkit)
        CreateDifficultyPanelUiToolkit();
    }

    // ============================================================
    // Selector de dificultad con UI Toolkit (UXML/USS desde Resources/UI)
    // Tipos con alias UIElements; busquedas con helpers propios
    // (sin extension methods Query/Q: solo API miembro)
    // ============================================================
    // Cache de UI Toolkit
    private static UIElements.PanelSettings cachedPanelSettings;
    private static UIElements.VisualTreeAsset cachedDifficultyTree;
    private static UIElements.StyleSheet cachedDifficultySheet;
    private static UIElements.VisualTreeAsset cachedWinTree;
    private static UIElements.StyleSheet cachedWinSheet;
    private GameObject winUiGo;

    // Cache de UI Toolkit para el HUD de vidas y el panel de fin de partida
    private static UIElements.VisualTreeAsset cachedLivesTree;
    private static UIElements.StyleSheet cachedLivesSheet;
    private static UIElements.VisualTreeAsset cachedGameOverTree;
    private static UIElements.StyleSheet cachedGameOverSheet;
    private UIElements.PanelSettings livesPanelSettings;
    private UIElements.PanelSettings gameOverPanelSettings;
    private GameObject livesUiGo;
    private GameObject gameOverUiGo;
    private bool livesHudReady;

    // Refs del HUD de vidas (UI Toolkit)
    private UIElements.Label livesTextUitk;
    private UIElements.Label livesChipHeartUitk;
    private UIElements.VisualElement livesChipUitk;
    private UIElements.VisualElement damageFlashUitk;
    private UIElements.VisualElement damageVignetteUitk;
    private UIElements.VisualElement lostBannerUitk;
    private UIElements.Label lostBannerTextUitk;
    private UIElements.VisualElement lostBannerShineUitk;
    private UIElements.Label minusOneUitk;
    private readonly UIElements.Label[] heartUitk = new UIElements.Label[3];
    // true si el USS del HUD cargo: cuando esta presente, el USS es la fuente
    // de verdad del color (los inline solo se aplican en modo fallback).
    private bool livesHudUssApplied;

    // State de Modo Endless
    private static bool isEndlessMode = false;
    private static int endlessCurrentLevel = 1;
    private static int endlessMaxRecord = 1;
    // Flag para continuar Endless sin mostrar el selector
    private static bool endlessContinuePending = false;

    // Con "Enter Play Mode Options > Disable Domain Reload" activado (para que el
    // Play sea rapido) los estaticos NO se reinician solos entre sesiones de Play.
    // Este metodo corre en cada entrada a Play Mode y restaura el estado de juego.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetEndlessStatics()
    {
        isEndlessMode = false;
        endlessCurrentLevel = 1;
        endlessMaxRecord = 1;
        endlessContinuePending = false;
    }

    private void CreateDifficultyPanelUiToolkit()
    {
        if (difficultyUiGo != null)
        {
            return;
        }

        // Al continuar en Endless no se vuelve a mostrar el selector de dificultad.
        if (endlessContinuePending)
        {
            return;
        }

        endlessMaxRecord = PlayerPrefs.GetInt("EndlessMaxRecord", 1);

        difficultyUiGo = new GameObject("DifficultyPanelUIToolkit");
        UIElements.UIDocument uiDoc = difficultyUiGo.AddComponent<UIElements.UIDocument>();

        // Reutilizar PanelSettings y Assets cargados para evitar la demora de compilación/inicialización por iteración
        if (cachedPanelSettings == null)
        {
            cachedPanelSettings = ScriptableObject.CreateInstance<UIElements.PanelSettings>();
            cachedPanelSettings.sortingOrder = 100;
            cachedPanelSettings.scaleMode = UIElements.PanelScaleMode.ScaleWithScreenSize;
            cachedPanelSettings.referenceResolution = new Vector2Int(1920, 1080);
            cachedPanelSettings.screenMatchMode = UIElements.PanelScreenMatchMode.MatchWidthOrHeight;
            cachedPanelSettings.match = 0.5f;
            UIElements.ThemeStyleSheet theme = Resources.Load<UIElements.ThemeStyleSheet>("UI/DifficultyDefaultTheme");
            if (theme != null)
            {
                cachedPanelSettings.themeStyleSheet = theme;
            }
        }
        uiDoc.panelSettings = cachedPanelSettings;

        if (cachedDifficultyTree == null)
        {
            cachedDifficultyTree = Resources.Load<UIElements.VisualTreeAsset>("UI/DifficultyPanel");
        }
        if (cachedDifficultyTree == null)
        {
            Debug.LogError("[Dificultad] No se encontro UI/DifficultyPanel.uxml en Resources.");
            Destroy(difficultyUiGo);
            difficultyUiGo = null;
            return;
        }

        UIElements.VisualElement root = cachedDifficultyTree.CloneTree();
        root.style.flexGrow = 1;
        root.style.width    = UIElements.Length.Percent(100);
        root.style.height   = UIElements.Length.Percent(100);
        root.style.position = UIElements.Position.Absolute;
        root.style.left     = 0;
        root.style.top      = 0;
        root.style.right    = 0;
        root.style.bottom   = 0;

        UIElements.VisualElement dimOverlay = FindByName(root, "dimOverlay");
        if (dimOverlay != null)
        {
            dimOverlay.style.flexGrow = 1;
            dimOverlay.style.alignItems = UIElements.Align.Center;
            dimOverlay.style.justifyContent = UIElements.Justify.Center;
        }

        if (cachedDifficultySheet == null)
        {
            cachedDifficultySheet = Resources.Load<UIElements.StyleSheet>("UI/DifficultyPanel");
        }
        if (cachedDifficultySheet != null)
        {
            root.styleSheets.Add(cachedDifficultySheet);
        }

        // Misma fuente que el resto de la UI del juego (recorrido recursivo)
        Font gameFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (gameFont != null)
        {
            ApplyFontToTexts(root, gameFont);
        }

        // Acciones de los botones de dificultad
        UIElements.Button easy = FindByName(root, "btnEasy") as UIElements.Button;
        UIElements.Button normal = FindByName(root, "btnNormal") as UIElements.Button;
        UIElements.Button hard = FindByName(root, "btnHard") as UIElements.Button;
        UIElements.Button hardcore = FindByName(root, "btnHardcore") as UIElements.Button;
        UIElements.Button endless = FindByName(root, "btnEndless") as UIElements.Button;

        if (easy != null) easy.clicked += () => SelectDifficulty(0);
        if (normal != null) normal.clicked += () => SelectDifficulty(1);
        if (hard != null) hard.clicked += () => SelectDifficulty(2);
        if (hardcore != null) hardcore.clicked += () => SelectDifficulty(3);
        if (endless != null) endless.clicked += () => SelectDifficulty(4);

        // Actualizar etiqueta del Record del Modo Endless
        UIElements.Label lblRecord = FindByName(root, "lblEndlessRecord") as UIElements.Label;
        if (lblRecord != null)
        {
            lblRecord.text = $"Récord alcanzado: Nivel {endlessMaxRecord}";
        }

        uiDoc.rootVisualElement.Add(root);
        difficultyUiReady = true;

        UIElements.VisualElement rainbowBorder = FindByName(root, "rainbowBorder");
        if (rainbowBorder != null)
        {
            StartCoroutine(AnimateRainbowBorder(rainbowBorder));
        }

        // Entrada escalonada (fade + subida) y pulso del boton Hardcore
        List<UIElements.VisualElement> staggered = new List<UIElements.VisualElement>();
        UIElements.VisualElement controlsPanel = FindByName(root, "controlsPanel");
        UIElements.VisualElement modal = FindByName(root, "modal");
        if (controlsPanel != null) staggered.Add(controlsPanel);
        if (modal != null) staggered.Add(modal);
        if (easy != null) staggered.Add(easy);
        if (normal != null) staggered.Add(normal);
        if (hard != null) staggered.Add(hard);
        if (hardcore != null) staggered.Add(hardcore);
        if (endless != null) staggered.Add(endless);
        StartCoroutine(StaggerIn(staggered));
        if (hardcore != null)
        {
            StartCoroutine(PulseHardcore(hardcore));
        }
        // Pulso suave de la franja del record Endless (pie de la card).
        // USS no soporta @keyframes en esta version de Unity, asi que el
        // pulso se anima desde C# con el mismo patron que PulseHardcore.
        UIElements.VisualElement recordBar = FindByName(root, "recordContainer");
        if (recordBar != null)
        {
            StartCoroutine(PulseEndlessRecord(recordBar));
        }
    }

    // ============================================================
    // HUD de vidas con UI Toolkit (LivesHud.uxml/.uss)
    // Se crea una vez (desde EnsureUi) y permanece toda la partida.
    // Si falla la carga, el HUD legacy uGUI sigue funcionando.
    // ============================================================
    private void CreateLivesHudUiToolkit()
    {
        if (livesUiGo != null)
        {
            return;
        }

        if (cachedLivesTree == null)
        {
            cachedLivesTree = Resources.Load<UIElements.VisualTreeAsset>("UI/LivesHud");
        }
        if (cachedLivesTree == null)
        {
            Debug.LogWarning("[Vidas] No se encontro UI/LivesHud.uxml en Resources; se usa el HUD legacy.");
            return;
        }

        livesUiGo = new GameObject("LivesHudUIToolkit");
        UIElements.UIDocument livesDoc = livesUiGo.AddComponent<UIElements.UIDocument>();

        // PanelSettings propio: por encima del canvas uGUI (0), por debajo del selector (100) y del panel de fin de partida (250).
        livesPanelSettings = ScriptableObject.CreateInstance<UIElements.PanelSettings>();
        livesPanelSettings.sortingOrder = 50;
        livesPanelSettings.scaleMode = UIElements.PanelScaleMode.ScaleWithScreenSize;
        livesPanelSettings.referenceResolution = new Vector2Int(1920, 1080);
        livesPanelSettings.screenMatchMode = UIElements.PanelScreenMatchMode.MatchWidthOrHeight;
        livesPanelSettings.match = 0.5f;
        UIElements.ThemeStyleSheet livesTheme = Resources.Load<UIElements.ThemeStyleSheet>("UI/DifficultyDefaultTheme");
        if (livesTheme != null)
        {
            livesPanelSettings.themeStyleSheet = livesTheme;
        }
        livesDoc.panelSettings = livesPanelSettings;

        UIElements.VisualElement root = cachedLivesTree.CloneTree();

        if (cachedLivesSheet == null)
        {
            cachedLivesSheet = Resources.Load<UIElements.StyleSheet>("UI/LivesHud");
        }
        if (cachedLivesSheet != null)
        {
            root.styleSheets.Add(cachedLivesSheet);
            livesHudUssApplied = true;
            Debug.Log("[Vidas] USS UI/LivesHud.uss aplicada.");
        }
        else
        {
            livesHudUssApplied = false;
            Debug.LogWarning("[Vidas] No se pudo cargar UI/LivesHud.uss; se aplican estilos inline de emergencia.");
            ApplyLivesHudInlineFallback(root);
        }

        Font gameFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (gameFont != null)
        {
            ApplyFontToTexts(root, gameFont);
        }

        livesTextUitk = FindByName(root, "livesText") as UIElements.Label;
        livesChipHeartUitk = FindByName(root, "livesChipHeart") as UIElements.Label;
        livesChipUitk = FindByName(root, "livesChip");
        damageFlashUitk = FindByName(root, "damageFlash");
        damageVignetteUitk = FindByName(root, "damageVignette");
        lostBannerUitk = FindByName(root, "lostBanner");
        lostBannerTextUitk = FindByName(root, "lostBannerText") as UIElements.Label;
        lostBannerShineUitk = FindByName(root, "lostBannerShine");
        minusOneUitk = FindByName(root, "minusOne") as UIElements.Label;

        heartUitk[0] = FindByName(root, "heart0") as UIElements.Label;
        heartUitk[1] = FindByName(root, "heart1") as UIElements.Label;
        heartUitk[2] = FindByName(root, "heart2") as UIElements.Label;

        livesDoc.rootVisualElement.Add(root);
        // Solo se marca como listo si la ref clave existe; si el UXML estuviera
        // roto, el fallback uGUI sigue vivo (sus elementos no se desactivan).
        livesHudReady = livesTextUitk != null;
    }

    // Oculta/muestra el panel del HUD de vidas (p.ej. bajo los overlays de
    // Victoria/GameOver para que no se transluzca).
    private void SetLivesHudActive(bool active)
    {
        if (livesUiGo != null)
        {
            livesUiGo.SetActive(active);
        }
    }

    // ============================================================
    // Banner de vida perdida + efectos de dano del HUD (UI Toolkit)
    // ============================================================
    private void ShowLostLifeBanner()
    {
        if (lostBannerUitk == null)
        {
            return;
        }
        if (lostBannerTextUitk != null)
        {
            if (lives <= 0)
            {
                lostBannerTextUitk.text = "¡SIN VIDAS!";
            }
            else if (lives == 1)
            {
                lostBannerTextUitk.text = "¡ÚLTIMA VIDA!";
            }
            else
            {
                lostBannerTextUitk.text = "¡PERDISTE UNA VIDA!";
            }
        }
        lostBannerUitk.RemoveFromClassList("hide");
        lostBannerUitk.AddToClassList("show");
        // Inline: garantiza visibilidad aunque el USS no este aplicado
        lostBannerUitk.style.opacity = 1f;
        lostBannerUitk.style.translate = new UIElements.Translate(
            new UIElements.Length(50f, UIElements.LengthUnit.Percent), 0f);
        if (lostBannerShineUitk != null)
        {
            StartCoroutine(SweepBannerShine());
        }
    }

    private void HideLostLifeBanner()
    {
        if (lostBannerUitk == null)
        {
            return;
        }
        lostBannerUitk.RemoveFromClassList("show");
        lostBannerUitk.AddToClassList("hide");
        // Inline: garantiza ocultamiento aunque el USS no este aplicado
        lostBannerUitk.style.opacity = 0f;
        lostBannerUitk.style.translate = new UIElements.Translate(
            new UIElements.Length(50f, UIElements.LengthUnit.Percent),
            new UIElements.Length(-22f, UIElements.LengthUnit.Pixel));
    }        // Barre el brillo dentro del banner (overflow hidden lo recorta).
        // El rango se calcula desde el ancho resuelto para cubrir cualquier
        // tamano de ventana; si aun no hay layout, usa un ancho por defecto.
    private IEnumerator SweepBannerShine()
    {
        float t = 0f;
        while (lostBannerShineUitk != null && lostBannerUitk != null && lostBannerUitk.ClassListContains("show"))
        {
            t += Time.unscaledDeltaTime * 1.7f;
            float u = (t % 2.4f) / 2.4f;
            float w = lostBannerUitk.resolvedStyle.width;
            if (w <= 0f)
            {
                w = 360f;
            }
            lostBannerShineUitk.style.translate = new UIElements.Translate(Mathf.Lerp(-w * 0.55f, w * 1.15f, u), 0f);
            yield return null;
        }
    }

    // Flash rojo: ataque rapido, decaimiento suave (timeScale = 0)
    private IEnumerator FlashDamageUi()
    {
        if (damageFlashUitk == null)
        {
            yield break;
        }
        float t = 0f;
        while (t < 0.5f && damageFlashUitk != null)
        {
            t += Time.unscaledDeltaTime;
            damageFlashUitk.style.opacity = 0.22f * (1f - Mathf.Clamp01(t / 0.28f));
            yield return null;
        }
        if (damageFlashUitk != null)
        {
            damageFlashUitk.style.opacity = 0f;
        }
    }

    // Pulso de los corazones restantes al perder uno
    private IEnumerator PulseHearts()
    {
        for (int i = 0; i < lives && i < heartUitk.Length; i++)
        {
            if (heartUitk[i] != null)
            {
                heartUitk[i].AddToClassList("heart--pulse");
            }
        }
        yield return new WaitForSecondsRealtime(0.3f);
        for (int i = 0; i < heartUitk.Length; i++)
        {
            if (heartUitk[i] != null)
            {
                heartUitk[i].RemoveFromClassList("heart--pulse");
            }
        }
    }

    // ============================================================
    // Fin de partida con UI Toolkit (GameOverPanel.uxml/.uss)
    // isLevelClear = true  -> variante "Nivel completado" (Endless)
    // isLevelClear = false -> variante "FIN DEL JUEGO"
    // Devuelve true si el panel se mostro; si no, el llamador usa el fallback uGUI.
    // ============================================================
    private bool CreateGameOverUiToolkit(bool isLevelClear)
    {
        if (gameOverUiGo != null)
        {
            Destroy(gameOverUiGo);
            gameOverUiGo = null;
        }

        cachedGameOverTree  = Resources.Load<UIElements.VisualTreeAsset>("UI/GameOverPanel");
        cachedGameOverSheet = Resources.Load<UIElements.StyleSheet>("UI/GameOverPanel");
        if (cachedGameOverTree == null)
        {
            Debug.LogError("[GameOver] No se encontro UI/GameOverPanel.uxml en Resources.");
            return false;
        }

        gameOverUiGo = new GameObject("GameOverPanelUIToolkit");
        UIElements.UIDocument goDoc = gameOverUiGo.AddComponent<UIElements.UIDocument>();

        gameOverPanelSettings = ScriptableObject.CreateInstance<UIElements.PanelSettings>();
        gameOverPanelSettings.sortingOrder = 250;
        gameOverPanelSettings.scaleMode = UIElements.PanelScaleMode.ScaleWithScreenSize;
        gameOverPanelSettings.referenceResolution = new Vector2Int(1920, 1080);
        gameOverPanelSettings.screenMatchMode = UIElements.PanelScreenMatchMode.MatchWidthOrHeight;
        gameOverPanelSettings.match = 0.5f;
        UIElements.ThemeStyleSheet theme = Resources.Load<UIElements.ThemeStyleSheet>("UI/DifficultyDefaultTheme");
        if (theme != null)
        {
            gameOverPanelSettings.themeStyleSheet = theme;
        }
        goDoc.panelSettings = gameOverPanelSettings;

        UIElements.VisualElement root = cachedGameOverTree.CloneTree();
        root.style.flexGrow = 1;
        root.style.width    = UIElements.Length.Percent(100);
        root.style.height   = UIElements.Length.Percent(100);
        root.style.position = UIElements.Position.Absolute;
        root.style.left     = 0;
        root.style.top      = 0;
        root.style.right    = 0;
        root.style.bottom   = 0;

        if (cachedGameOverSheet != null)
        {
            root.styleSheets.Add(cachedGameOverSheet);
            Debug.Log("[GameOver] USS UI/GameOverPanel.uss aplicada.");
        }
        else
        {
            Debug.LogWarning("[GameOver] No se pudo cargar UI/GameOverPanel.uss; se aplican estilos inline de emergencia.");
            ApplyGameOverInlineFallback(root, isLevelClear);
        }

        // Forzar visibilidad del overlay y la tarjeta (evita congelamiento con Time.timeScale = 0)
        UIElements.VisualElement goOverlay = FindByName(root, "goOverlay");
        if (goOverlay != null)
        {
            goOverlay.style.flexGrow   = 1;
            goOverlay.style.alignItems = UIElements.Align.Center;
            goOverlay.style.justifyContent = UIElements.Justify.Center;
            goOverlay.style.backgroundColor = new Color(0.02f, 0.027f, 0.07f, 0.94f);
        }

        UIElements.VisualElement goCard = FindByName(root, "goCard");
        if (goCard != null)
        {
            goCard.style.opacity = 1f;
            goCard.AddToClassList("show");
        }

        Font gameFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (gameFont != null)
        {
            ApplyFontToTexts(root, gameFont);
        }

        // Variante de color sobre el root (cambia el acento via variable CSS)
        root.EnableInClassList("level-clear", isLevelClear);

        UIElements.Label title          = FindByName(root, "goTitle")            as UIElements.Label;
        UIElements.Label subtitle       = FindByName(root, "goSubtitle")         as UIElements.Label;
        UIElements.Label divStar        = FindByName(root, "goDivStar")          as UIElements.Label;
        UIElements.Label icon           = FindByName(root, "goIcon")             as UIElements.Label;

        UIElements.Label statEnemies    = FindByName(root, "goStatEnemiesValue") as UIElements.Label;
        UIElements.Label statBombs      = FindByName(root, "goStatBombsValue")   as UIElements.Label;
        UIElements.Label statTime       = FindByName(root, "goStatTimeValue")    as UIElements.Label;
        UIElements.Label statLevelLabel = FindByName(root, "goStatLevelLabel")   as UIElements.Label;
        UIElements.Label statLevelValue = FindByName(root, "goStatLevelValue")   as UIElements.Label;
        UIElements.Label statLevelIcon  = FindByName(root, "goStatLevelIcon")    as UIElements.Label;

        UIElements.VisualElement record  = FindByName(root, "goRecord");
        UIElements.Label recordKicker    = FindByName(root, "goRecordKicker")    as UIElements.Label;
        UIElements.Label recordText      = FindByName(root, "goRecordText")      as UIElements.Label;

        UIElements.Button btnPrimary     = FindByName(root, "btnPrimary")        as UIElements.Button;
        UIElements.Button btnMenu        = FindByName(root, "btnMenu")           as UIElements.Button;
        UIElements.Label btnPrimaryLabel = FindByName(root, "btnPrimaryLabel")   as UIElements.Label;
        UIElements.Label btnPrimaryIcon  = FindByName(root, "btnPrimaryIcon")    as UIElements.Label;

        if (statEnemies != null) statEnemies.text = totalEnemiesKilled.ToString();
        if (statBombs   != null) statBombs.text   = playerBombsPlaced.ToString();
        if (statTime != null)
        {
            float elapsed  = Time.time - levelStartTime;
            int minutes    = Mathf.FloorToInt(elapsed / 60f);
            int seconds    = Mathf.FloorToInt(elapsed % 60f);
            statTime.text  = minutes > 0 ? $"{minutes}m {seconds}s" : $"{seconds}s";
        }

        if (isLevelClear)
        {
            if (title != null)           title.text           = "\u00a1NIVEL COMPLETADO!";
            if (subtitle != null)        subtitle.text        = $"Llegaste hasta el Nivel {endlessCurrentLevel - 1}";
            if (divStar != null)         divStar.text         = "\u2605";
            if (icon != null)            icon.text            = "\u2605";
            if (btnPrimaryLabel != null) btnPrimaryLabel.text = $"Continuar al Nivel {endlessCurrentLevel}";
            if (btnPrimaryIcon  != null) btnPrimaryIcon.text  = "\u25b6";
            if (btnPrimary != null)      btnPrimary.clicked   += () => { DestroyGameOverUi(); ContinueEndless(); };
            if (statLevelLabel != null)  statLevelLabel.text  = "Nivel";
            if (statLevelValue != null)  statLevelValue.text  = (endlessCurrentLevel - 1).ToString();
            if (statLevelIcon  != null)  statLevelIcon.text   = "\u2605";
        }
        else
        {
            if (title != null) title.text = "FIN DEL JUEGO";
            if (subtitle != null)
            {
                subtitle.text = isEndlessMode
                    ? $"Llegaste hasta el Nivel {endlessCurrentLevel}"
                    : "Has perdido todas tus vidas";
            }
            if (btnPrimaryLabel != null) btnPrimaryLabel.text = "Reiniciar";
            if (btnPrimaryIcon  != null) btnPrimaryIcon.text  = "\u25b6";
            if (btnPrimary != null)      btnPrimary.clicked   += () => { DestroyGameOverUi(); RestartScene(); };
            if (statLevelLabel != null)  statLevelLabel.text  = isEndlessMode ? "Nivel" : "Vidas";
            if (statLevelValue != null)  statLevelValue.text  = isEndlessMode ? endlessCurrentLevel.ToString() : lives.ToString();
            if (statLevelIcon  != null)  statLevelIcon.text   = isEndlessMode ? "\u2605" : "\u2665";
        }

        if (btnMenu != null) btnMenu.clicked += () => { DestroyGameOverUi(); GoToMenu(); };

        if (record != null)
        {
            if (isEndlessMode)
            {
                bool newRecord = !isLevelClear && endlessCurrentLevel >= endlessMaxRecord && endlessMaxRecord > 1;
                if (recordKicker != null) recordKicker.text = newRecord ? "NUEVO R\u00c9CORD" : "R\u00c9CORD ACTUAL";
                if (recordText   != null) recordText.text   = $"R\u00e9cord alcanzado: Nivel {endlessMaxRecord}";
                record.style.display = UIElements.DisplayStyle.Flex;
                StartCoroutine(ShowGameOverRecord(record, isLevelClear ? 0.75f : 0.95f));
            }
            else
            {
                record.style.display = UIElements.DisplayStyle.None;
            }
        }

        goDoc.rootVisualElement.Add(root);
        StartCoroutine(ShowGameOverEnter(root));

        UIElements.VisualElement accent = FindByName(root, "goAccent");
        if (accent != null)
        {
            StartCoroutine(AnimateGameOverAccent(accent, isLevelClear));
        }

        return true;
    }

    private IEnumerator ShowGameOverEnter(UIElements.VisualElement root)
    {
        yield return new WaitForSecondsRealtime(0.05f);
        UIElements.VisualElement card = FindByName(root, "goCard");
        if (card != null)
        {
            card.AddToClassList("show");
        }
    }

    private IEnumerator ShowGameOverRecord(UIElements.VisualElement record, float delay)
    {
        yield return new WaitForSecondsRealtime(delay);
        if (record != null && record.panel != null)
        {
            record.AddToClassList("show");
        }
    }

    private IEnumerator ShowWinScreen()
    {
        EnsureUi();
        Time.timeScale = 0f;
        if (winUiGo != null) Destroy(winUiGo);
        winUiGo = new GameObject("WinPanelUIToolkit");
        UIElements.UIDocument winDoc = winUiGo.AddComponent<UIElements.UIDocument>();

        if (cachedPanelSettings == null)
        {
            cachedPanelSettings = ScriptableObject.CreateInstance<UIElements.PanelSettings>();
            cachedPanelSettings.sortingOrder = 200;
        }
        winDoc.panelSettings = cachedPanelSettings;

        cachedWinTree  = Resources.Load<UIElements.VisualTreeAsset>("UI/WinPanel");
        cachedWinSheet = Resources.Load<UIElements.StyleSheet>("UI/WinPanel");
        if (cachedWinTree == null)
        {
            Debug.LogError("[Victoria] No se encontro UI/WinPanel.uxml en Resources.");
            if (uiCanvas != null) uiCanvas.gameObject.SetActive(true);
            yield break;
        }

        UIElements.VisualElement root = cachedWinTree.CloneTree();

        if (cachedWinSheet != null)
            root.styleSheets.Add(cachedWinSheet);

        Font gameFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (gameFont != null) ApplyFontToTexts(root, gameFont);

        UIElements.Label lblEnemies = FindByName(root, "statEnemiesValue") as UIElements.Label;
        UIElements.Label lblBombs   = FindByName(root, "statBombsValue")   as UIElements.Label;
        UIElements.Label lblTime    = FindByName(root, "statTimeValue")    as UIElements.Label;
        UIElements.Label lblLives   = FindByName(root, "statLivesValue")   as UIElements.Label;

        if (lblEnemies != null) lblEnemies.text = totalEnemiesKilled.ToString();
        if (lblBombs != null)   lblBombs.text   = playerBombsPlaced.ToString();
        if (lblTime != null)
        {
            float elapsed = Time.time - levelStartTime;
            int minutes = Mathf.FloorToInt(elapsed / 60f);
            int seconds = Mathf.FloorToInt(elapsed % 60f);
            lblTime.text = minutes > 0 ? $"{minutes}m {seconds}s" : $"{seconds}s";
        }
        if (lblLives != null)   lblLives.text   = lives.ToString();

        UIElements.Button btnPlay = FindByName(root, "btnPlayAgain") as UIElements.Button;
        UIElements.Button btnMenu = FindByName(root, "btnMenu") as UIElements.Button;
        if (btnPlay != null) btnPlay.clicked += () => { DestroyWinUi(); RestartScene(); };
        if (btnMenu  != null) btnMenu.clicked  += () => { DestroyWinUi(); GoToMenu(); };

        winDoc.rootVisualElement.Add(root);

        UIElements.VisualElement goldBorder = FindByName(root, "goldBorder");
        if (goldBorder != null) StartCoroutine(AnimateGoldBorder(goldBorder));

        yield return new WaitForSecondsRealtime(0.05f);
        UIElements.VisualElement winCard = FindByName(root, "winCard");
        if (winCard != null) winCard.AddToClassList("show");
    }


    private void DestroyWinUi()
    {
        if (winUiGo != null)
        {
            Destroy(winUiGo);
            winUiGo = null;
        }
        if (uiCanvas != null) uiCanvas.gameObject.SetActive(true);
        SetLivesHudActive(true);
    }

    private IEnumerator AnimateGoldBorder(UIElements.VisualElement border)
    {
        float t = 0f;
        // Paleta de colores dorados / victoria
        Color[] palette = new Color[]
        {
            new Color(1.0f, 0.84f, 0.00f, 1f), // oro puro
            new Color(1.0f, 0.95f, 0.46f, 1f), // amarillo claro
            new Color(0.00f, 0.90f, 0.46f, 1f), // verde esmeralda
            new Color(1.0f, 0.84f, 0.00f, 1f), // vuelta al oro
        };
        while (border != null && border.panel != null)
        {
            t += Time.unscaledDeltaTime * 0.9f;

            // Desplazamiento de fase por lado para que el color viaje por el borde
            float hTop    = (t + 0.00f) % 1f;
            float hRight  = (t + 0.25f) % 1f;
            float hBottom = (t + 0.50f) % 1f;
            float hLeft   = (t + 0.75f) % 1f;

            border.style.borderTopColor    = SampleGoldPalette(hTop,    palette);
            border.style.borderRightColor  = SampleGoldPalette(hRight,  palette);
            border.style.borderBottomColor = SampleGoldPalette(hBottom, palette);
            border.style.borderLeftColor   = SampleGoldPalette(hLeft,   palette);

            yield return null;
        }
    }

    private static Color SampleGoldPalette(float t, Color[] palette)
    {
        if (palette == null || palette.Length == 0) return Color.yellow;
        float scaled = t * (palette.Length - 1);
        int   idx    = Mathf.FloorToInt(scaled);
        float frac   = scaled - idx;
        idx = Mathf.Clamp(idx, 0, palette.Length - 2);
        return Color.Lerp(palette[idx], palette[idx + 1], frac);
    }

    /// <summary>
    /// Bucle principal: input, colocacion de bombas, movimiento, facing y
    /// reproduccion de los frames idle (respiracion) al quedarse quieto.
    /// </summary>
    private void Update()
    {
        if (isGameOver || isGameWon) return;
        // Mientras el selector de dificultad esta abierto no se procesa input.
        if (difficultyUiGo != null) return;

        if (Input.GetKeyDown(bombKey))
        {
            TryPlaceBomb();
        }

        Vector2 input = ReadInputDirection();
        if (input.sqrMagnitude > 0.0001f)
        {
            // Durante el gesto de colocar bomba no se pisa el sprite (los frames del gesto mandan).
            if (!bombPlacePlaying) UpdateFacing(input);
            TryMove(input);
        }
        else
        {
            // Quieto: frames idle si estan listos; si no, sprite estatico de la ultima direccion.
            if (!bombPlacePlaying && !PlayIdleFrames())
            {
                if (lastDirectionalSprite != null)
                {
                    ApplySprite(lastDirectionalSprite, lastDirectionalFlip);
                }
            }
        }

        CheckDoorWin();
    }

    private void CheckDoorWin()
    {
        if (!isDoorRevealed || !isDoorOpen || sceneGrid == null) return;
        Vector3Int playerCell = sceneGrid.WorldToCell(transform.position);
        if (playerCell == doorCell)
        {
            WinGame();
        }
    }

    private void WinGame()
    {
        if (isGameWon) return;
        isGameWon = true;

        if (isEndlessMode)
        {
            // En Endless, completar el nivel usa el panel "NIVEL COMPLETADO" con Continuar.
            StartCoroutine(ShowEndlessLevelClear());
        }
        else
        {
            StartCoroutine(ShowWinScreen());
        }
    }

    private IEnumerator ShowEndlessLevelClear()
    {
        EnsureUi();
        Time.timeScale = 0f;
        if (hitOverlay != null)
        {
            hitOverlay.color = new Color(0f, 0f, 0f, 0f);
            hitOverlay.gameObject.SetActive(false);
        }
        if (livesHudReady)
        {
            SetLivesHudActive(false);
        }
        if (CreateGameOverUiToolkit(true))
        {
            if (gameOverRoot != null) gameOverRoot.gameObject.SetActive(false);
            if (uiCanvas != null) uiCanvas.gameObject.SetActive(false);
        }
        else
        {
            // Fallback: si no cargo el panel UI Toolkit, no dejar la partida congelada.
            Debug.LogWarning("[Victoria] No se pudo crear el panel de nivel completado; se reanuda.");
            isGameWon = false;
            Time.timeScale = 1f;
        }
        yield break;
    }

    private Vector2 ReadInputDirection()
    {
        float x = 0f;
        float y = 0f;

        if (Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.A)) x -= 1f;
        if (Input.GetKey(KeyCode.RightArrow) || Input.GetKey(KeyCode.D)) x += 1f;
        if (Input.GetKey(KeyCode.DownArrow) || Input.GetKey(KeyCode.S)) y -= 1f;
        if (Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.W)) y += 1f;

        Vector2 dir = new Vector2(x, y);
        return dir.sqrMagnitude > 1f ? dir.normalized : dir;
    }

    private void UpdateFacing(Vector2 dir)
    {
        if (Mathf.Abs(dir.x) >= Mathf.Abs(dir.y))
        {
            facingDir = new Vector2(dir.x < 0f ? -1f : 1f, 0f);
            if (dir.x < 0f)
            {
                ApplySprite(izquierda, false);
            }
            else if (dir.x > 0f)
            {
                if (usarFlipParaDerecha && izquierda != null)
                {
                    ApplySprite(izquierda, true);
                }
                else
                {
                    ApplySprite(derecha, false);
                }
            }
            return;
        }

        if (dir.y > 0f)
        {
            facingDir = new Vector2(0f, 1f);
            ApplySprite(atras, false);
            return;
        }

        ApplySprite(frente, false);
    }

    /// <summary>
    /// Reproduce los frames de IDLE segun la ultima direccion dominante:
    ///  - horizontal (izq/der): idleFrames (miran a la izquierda; flipX a la derecha)
    ///  - vertical abajo (frente): idleFramesFrente
    ///  - vertical arriba (atras): idleFramesAtras
    /// Devuelve true si el idle se encargo del sprite; false -> sprite estatico.
    /// </summary>
    private bool PlayIdleFrames()
    {
        if (!walkFramesReady || sr == null)
        {
            return false;
        }

        Sprite[] frames = null;
        bool flip = false;

        if (Mathf.Abs(facingDir.x) >= Mathf.Abs(facingDir.y))
        {
            frames = idleFrames;
            flip = facingDir.x > 0f;
        }
        else if (facingDir.y > 0f)
        {
            frames = idleFramesAtras;
        }
        else
        {
            frames = idleFramesFrente;
        }

        if (frames == null || frames.Length < 2)
        {
            return false;
        }

        idleFrameClock += Time.deltaTime;
        float fps = Mathf.Max(1f, idleFrameFps);
        int frameIndex = Mathf.FloorToInt(idleFrameClock * fps) % frames.Length;
        Sprite next = frames[frameIndex];
        if (sr.sprite != next || sr.flipX != flip)
        {
            sr.flipX = flip;
            sr.sprite = next;
        }
        return true;
    }

    private void TryMove(Vector2 dir)
    {
        Vector3 delta = new Vector3(dir.x, dir.y, 0f) * moveSpeed * Time.deltaTime;

        // ReadInputDirection devuelve 0 exacto en el eje sin pulsar, asi que
        // estos flags detectan movimiento puramente horizontal/vertical.
        bool horizontalOnly = Mathf.Abs(dir.x) > 0.0001f && Mathf.Abs(dir.y) < 0.0001f;
        bool verticalOnly = Mathf.Abs(dir.y) > 0.0001f && Mathf.Abs(dir.x) < 0.0001f;

        // Eje X con limite exacto: la caja de colision nunca entra en muros.
        Vector3 afterX = MoveAxisClamped(transform.position, delta.x, 0);
        // Lane assist SOLO en movimiento puramente horizontal (centra la fila).
        // Aplicarlo en diagonal o con dy~0 arrastraba la X de vuelta al centro
        // de la celda y cancelaba el avance: el jugador no podia moverse.
        if (horizontalOnly) afterX = SnapPerpendicularToCell(afterX, 0);
        transform.position = afterX;

        // Eje Y con limite exacto.
        Vector3 afterY = MoveAxisClamped(transform.position, delta.y, 1);
        // Lane assist SOLO en movimiento puramente vertical (centra la columna).
        if (verticalOnly) afterY = SnapPerpendicularToCell(afterY, 1);
        transform.position = afterY;
    }

    /// <summary>
    /// Mueve el jugador a lo largo de un eje. Si el destino esta bloqueado,
    /// avanza solo hasta el borde exacto del obstaculo mas cercano (BoxCast y Grid),
    /// de modo que la caja de colision queda pegada al muro sin penetrarlo
    /// ni atravesar ni un milimetro del tile.
    /// </summary>
    private Vector3 MoveAxisClamped(Vector3 from, float amount, int axis)
    {
        if (Mathf.Abs(amount) < 0.0001f)
        {
            return from;
        }

        float sign = Mathf.Sign(amount);
        Vector3 target = from;
        if (axis == 0) target.x += amount; else target.y += amount;
        target.z = from.z;

        if (CanMoveTo(target))
        {
            return target;
        }

        float size = Mathf.Max(0.1f, tileSize * collisionSizeMultiplier);
        float half = size * 0.5f;
        float fromCoord = (axis == 0) ? from.x : from.y;
        float toCoord = (axis == 0) ? target.x : target.y;
        float finalCoord = fromCoord; // por defecto: no moverse si no hay espacio

        // 1. Clampeo por Grid de Tilemaps (paredes y obstaculos en celdas de Tilemap)
        if (sceneGrid != null)
        {
            CacheTilemaps();
            Vector3Int fromCell = sceneGrid.WorldToCell(from);
            int step = (int)sign;

            if (axis == 0) // movimiento horizontal (X)
            {
                int targetCellX = fromCell.x + step;
                // Verificar si alguna celda adyacente en X contiene pared u obstaculo
                float perpHalf = half - 0.001f;
                int minCellY = sceneGrid.WorldToCell(new Vector3(from.x, from.y - perpHalf, 0f)).y;
                int maxCellY = sceneGrid.WorldToCell(new Vector3(from.x, from.y + perpHalf, 0f)).y;

                bool wallFound = false;
                for (int cy = minCellY; cy <= maxCellY; cy++)
                {
                    Vector3Int checkCell = new Vector3Int(targetCellX, cy, 0);
                    if ((wallTilemap != null && wallTilemap.HasTile(checkCell)) ||
                        (obstacleTilemap != null && obstacleTilemap.HasTile(checkCell)))
                    {
                        wallFound = true;
                        break;
                    }
                }

                if (wallFound)
                {
                    Vector3 cellWorld = sceneGrid.CellToWorld(new Vector3Int(targetCellX, fromCell.y, 0));
                    float wallEdge = (sign > 0f) ? cellWorld.x : (cellWorld.x + sceneGrid.cellSize.x);
                    float clampedX = wallEdge - sign * half;
                    if ((sign > 0f && clampedX > fromCoord && clampedX < toCoord) ||
                        (sign < 0f && clampedX < fromCoord && clampedX > toCoord))
                    {
                        toCoord = clampedX;
                    }
                    else if ((sign > 0f && clampedX <= fromCoord) || (sign < 0f && clampedX >= fromCoord))
                    {
                        toCoord = fromCoord;
                    }
                }
            }
            else // movimiento vertical (Y)
            {
                int targetCellY = fromCell.y + step;
                // Verificar si alguna celda adyacente en Y contiene pared u obstaculo
                float perpHalf = half - 0.001f;
                int minCellX = sceneGrid.WorldToCell(new Vector3(from.x - perpHalf, from.y, 0f)).x;
                int maxCellX = sceneGrid.WorldToCell(new Vector3(from.x + perpHalf, from.y, 0f)).x;

                bool wallFound = false;
                for (int cx = minCellX; cx <= maxCellX; cx++)
                {
                    Vector3Int checkCell = new Vector3Int(cx, targetCellY, 0);
                    if ((wallTilemap != null && wallTilemap.HasTile(checkCell)) ||
                        (obstacleTilemap != null && obstacleTilemap.HasTile(checkCell)))
                    {
                        wallFound = true;
                        break;
                    }
                }

                if (wallFound)
                {
                    Vector3 cellWorld = sceneGrid.CellToWorld(new Vector3Int(fromCell.x, targetCellY, 0));
                    float wallEdge = (sign > 0f) ? cellWorld.y : (cellWorld.y + sceneGrid.cellSize.y);
                    float clampedY = wallEdge - sign * half;
                    if ((sign > 0f && clampedY > fromCoord && clampedY < toCoord) ||
                        (sign < 0f && clampedY < fromCoord && clampedY > toCoord))
                    {
                        toCoord = clampedY;
                    }
                    else if ((sign > 0f && clampedY <= fromCoord) || (sign < 0f && clampedY >= fromCoord))
                    {
                        toCoord = fromCoord;
                    }
                }
            }
        }

        // 2. Clampeo por BoxCast de Physics2D
        Vector2 boxSize = new Vector2(size * 0.98f, size * 0.98f);
        Vector2 rayDir = (axis == 0) ? new Vector2(sign, 0f) : new Vector2(0f, sign);
        RaycastHit2D[] hits = Physics2D.BoxCastAll(from, boxSize, 0f, rayDir, Mathf.Abs(amount) + 0.1f, bloqueoMask);

        for (int i = 0; i < hits.Length; i++)
        {
            Collider2D hit = hits[i].collider;
            if (IsIgnorableCollider(hit))
            {
                continue;
            }

            float edge = (axis == 0) ? hits[i].point.x : hits[i].point.y;
            float clamped = edge - sign * half;
            if (sign > 0f && clamped > fromCoord && clamped < toCoord)
            {
                toCoord = clamped;
            }
            else if (sign < 0f && clamped < fromCoord && clamped > toCoord)
            {
                toCoord = clamped;
            }
            else if ((sign > 0f && clamped <= fromCoord) || (sign < 0f && clamped >= fromCoord))
            {
                toCoord = fromCoord;
            }
            break;
        }

        finalCoord = toCoord;
        if (axis == 0) target.x = finalCoord; else target.y = finalCoord;
        return target;
    }

    /// <summary>
    /// Alineacion a la calle (lane assist): si tras moverse en un eje la
    /// posicion queda muy cerca del centro de la celda en el eje perpendicular
    /// (menos de 15% del tile), la centra. Asi entrar a pasillos de 1 tile y
    /// doblar esquinas sigue siendo comodo aunque la caja de colision sea casi
    /// del tile entero. Usa el Grid real (WorldToCell/CellToWorld) para el
    /// centro de la celda, robusto a origenes desplazados. Nunca cruza muros:
    /// el salto es menor al radio de la celda (0.15 &lt; 0.5 tiles), asi que
    /// siempre aterriza en la misma celda libre.
    /// </summary>
    private Vector3 SnapPerpendicularToCell(Vector3 pos, int movedAxis)
    {
        if (sceneGrid == null)
        {
            return pos;
        }

        float snap = tileSize * 0.15f;
        Vector3Int cell = sceneGrid.WorldToCell(pos);
        Vector3 center = sceneGrid.CellToWorld(cell) + sceneGrid.cellSize * 0.5f;
        center.z = pos.z;

        if (movedAxis == 0) // movi en X -> centrar Y
        {
            if (Mathf.Abs(pos.y - center.y) < snap)
            {
                pos.y = center.y;
            }
        }
        else // movi en Y -> centrar X
        {
            if (Mathf.Abs(pos.x - center.x) < snap)
            {
                pos.x = center.x;
            }
        }
        return pos;
    }

    private bool IsTileBlockedByGrid(Vector3 worldPos, float size)
    {
        if (sceneGrid == null) return false;
        CacheTilemaps();

        float half = size * 0.5f;
        float epsilon = 0.001f;

        Vector3 minPos = new Vector3(worldPos.x - half + epsilon, worldPos.y - half + epsilon, 0f);
        Vector3 maxPos = new Vector3(worldPos.x + half - epsilon, worldPos.y + half - epsilon, 0f);

        Vector3Int minCell = sceneGrid.WorldToCell(minPos);
        Vector3Int maxCell = sceneGrid.WorldToCell(maxPos);

        for (int x = minCell.x; x <= maxCell.x; x++)
        {
            for (int y = minCell.y; y <= maxCell.y; y++)
            {
                Vector3Int cell = new Vector3Int(x, y, 0);
                if (wallTilemap != null && wallTilemap.HasTile(cell))
                {
                    return true;
                }
                if (obstacleTilemap != null && obstacleTilemap.HasTile(cell))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private bool CanMoveTo(Vector3 worldPos)
    {
        float size = Mathf.Max(0.1f, tileSize * collisionSizeMultiplier);
        if (IsTileBlockedByGrid(worldPos, size))
        {
            return false;
        }

        Collider2D[] hits = Physics2D.OverlapBoxAll(worldPos, new Vector2(size, size), 0f, bloqueoMask);

        for (int i = 0; i < hits.Length; i++)
        {
            Collider2D hit = hits[i];
            // Ignorar triggers, coliders propios del jugador,
            // y coliders de bombas que el propio jugador colocó
            if (IsIgnorableCollider(hit))
            {
                continue;
            }

            return false;
        }

        return true;
    }

    // Un collider se ignora si es trigger, propio del jugador, o si es una bomba
    // en la que el jugador esta actualmente parado (permitiendole salir libremente).
    private bool IsIgnorableCollider(Collider2D hit)
    {
        if (hit == null || hit.isTrigger || IsOwnCollider(hit))
        {
            return true;
        }

        // Si el collider pertenece a una bomba (propia o de un enemigo):
        // Si el jugador esta solapado con la bomba, le permite salir en cualquier direccion.
        if (ownBombColliders.Contains(hit) || hit.gameObject.name.StartsWith("Bomb") || hit.GetComponent<CircleCollider2D>() != null)
        {
            float size = tileSize * collisionSizeMultiplier;
            Bounds playerBounds = new Bounds(transform.position, new Vector3(size, size, 1f));
            if (hit.bounds.Intersects(playerBounds))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Posiciona al jugador en el casillero de la esquina SUPERIOR izquierda.
    /// Usa las coordenadas de mundo reales (sceneGrid.CellToWorld) para garantizar
    /// que sea la celda mas arriba y mas a la izquierda en pantalla.
    /// </summary>
    private void Start()
    {
        SetupDoor();
    }

    private void SetupDoor()
    {
        CacheTilemaps();
        if (floorTilemap == null)
        {
            Debug.LogError("[Puerta] floorTilemap es null en SetupDoor!");
            return;
        }

        BoundsInt bounds = floorTilemap.cellBounds;
        List<Vector3Int> floorCells = new List<Vector3Int>();

        for (int x = bounds.xMin; x < bounds.xMax; x++)
        {
            for (int y = bounds.yMin; y < bounds.yMax; y++)
            {
                Vector3Int pos = new Vector3Int(x, y, 0);
                if (floorTilemap.HasTile(pos))
                {
                    // Evitar celdas que tengan paredes indestructibles.
                    if (wallTilemap == null || !wallTilemap.HasTile(pos))
                    {
                        floorCells.Add(pos);
                    }
                }
            }
        }

        if (floorCells.Count > 0)
        {
            // Esquina inferior derecha: se maximiza (x - y).
            floorCells.Sort((a, b) => (b.x - b.y).CompareTo(a.x - a.y));
            doorCell = floorCells[0];
        }
        else
        {
            doorCell = new Vector3Int(9999, 9999, 0);
        }

        // Si hay un obstaculo rompible en la celda exacta de la puerta, la
        // puerta arranca OCULTA y se revela al destruirlo (ver BreakObstaclesInDirection).
        bool doorCovered = obstacleTilemap != null && obstacleTilemap.HasTile(doorCell);

        doorGo = new GameObject("Puerta");
        doorRenderer = doorGo.AddComponent<SpriteRenderer>();
        doorRenderer.sprite = puertaCerradaSprite;
        doorRenderer.sortingOrder = 5;
        doorGo.SetActive(!doorCovered);
        isDoorRevealed = !doorCovered;

        if (sceneGrid != null)
        {
            Vector3 origin = sceneGrid.CellToWorld(doorCell);
            doorGo.transform.position = origin + new Vector3(sceneGrid.cellSize.x * 0.5f, sceneGrid.cellSize.y * 0.5f, 0f);
        }

        FitSpriteToTile(doorRenderer, tileSize);
    }

    private void SetTopLeftSpawn()
    {
        CacheTilemaps();
        if (sceneGrid == null)
        {
            sceneGrid = FindFirstObjectByType<Grid>();
        }
        if (sceneGrid == null) return;

        BoundsInt bounds = default;
        bool foundBounds = false;
        if (floorTilemap != null) { bounds = floorTilemap.cellBounds; foundBounds = true; }
        else if (wallTilemap != null) { bounds = wallTilemap.cellBounds; foundBounds = true; }
        else if (obstacleTilemap != null) { bounds = obstacleTilemap.cellBounds; foundBounds = true; }

        if (!foundBounds) return;

        List<Vector3Int> validCells = new List<Vector3Int>();

        for (int x = bounds.xMin; x < bounds.xMax; x++)
        {
            for (int y = bounds.yMin; y < bounds.yMax; y++)
            {
                Vector3Int cell = new Vector3Int(x, y, 0);
                // Buscar celdas de piso que NO contengan pared indestructible.
                if (wallTilemap == null || !wallTilemap.HasTile(cell))
                {
                    if (floorTilemap == null || floorTilemap.HasTile(cell))
                    {
                        validCells.Add(cell);
                    }
                }
            }
        }

        if (validCells.Count > 0)
        {
            // Ordenar por posicion de mundo real:
            // 1. Mayor Y en mundo (arriba del todo en pantalla)
            // 2. Menor X en mundo (izquierda del todo en pantalla)
            validCells.Sort((a, b) =>
            {
                Vector3 wA = sceneGrid.CellToWorld(a);
                Vector3 wB = sceneGrid.CellToWorld(b);
                int yCmp = wB.y.CompareTo(wA.y); // Y mayor arriba
                if (yCmp != 0) return yCmp;
                return wA.x.CompareTo(wB.x); // X menor a la izquierda
            });

            Vector3Int spawnCell = validCells[0];

            // Limpiar obstaculos destruibles alrededor del spawn ANTES de posicionar al jugador
            if (obstacleTilemap != null)
            {
                obstacleTilemap.SetTile(spawnCell, null);
                obstacleTilemap.SetTile(spawnCell + new Vector3Int(1, 0, 0), null);
                obstacleTilemap.SetTile(spawnCell + new Vector3Int(-1, 0, 0), null);
                obstacleTilemap.SetTile(spawnCell + new Vector3Int(0, 1, 0), null);
                obstacleTilemap.SetTile(spawnCell + new Vector3Int(0, -1, 0), null);
                obstacleTilemap.SetTile(spawnCell + new Vector3Int(1, -1, 0), null);
            }

            Vector3 center = sceneGrid.CellToWorld(spawnCell) + sceneGrid.cellSize * 0.5f;
            center.z = transform.position.z;
            transform.position = center;
        }
    }

    private bool HasAnyOpenAdjacentTile(Vector3 worldPos)
    {
        if (sceneGrid == null) return true;
        Vector3Int currentCell = sceneGrid.WorldToCell(worldPos);

        Vector3Int[] dirs = new Vector3Int[]
        {
            new Vector3Int(1, 0, 0),
            new Vector3Int(-1, 0, 0),
            new Vector3Int(0, 1, 0),
            new Vector3Int(0, -1, 0)
        };

        for (int i = 0; i < dirs.Length; i++)
        {
            Vector3Int neighbor = currentCell + dirs[i];
            if (floorTilemap != null && floorTilemap.HasTile(neighbor))
            {
                bool isWall = wallTilemap != null && wallTilemap.HasTile(neighbor);
                bool isObstacle = obstacleTilemap != null && obstacleTilemap.HasTile(neighbor);
                if (!isWall && !isObstacle)
                {
                    return true; // Hay al menos un casillero adyacente libre para escapar
                }
            }
        }
        return false;
    }

    /// <summary>
    /// Centra al jugador en la celda del Grid real (WorldToCell + CellToWorld +
    /// media celda). El snap viejo redondeaba a coordenadas enteras, que son
    /// las ESQUINAS de las celdas: el jugador aterrizaba tocando 4 celdas a la
    /// vez y, con la caja de colision casi del tile entero (0.9), quedaba
    /// solapado con un muro y atascado sin poder moverse.
    /// </summary>
    private void SnapToGrid()
    {
        if (sceneGrid == null)
        {
            // Sin grid no hay celdas a las que centrarse (y el snap viejo a
            // coordenadas enteras aterrizaba en esquinas, dentro de muros):
            // no reposicionar.
            return;
        }

        Vector3Int cell = sceneGrid.WorldToCell(transform.position);
        Vector3 center = sceneGrid.CellToWorld(cell) + sceneGrid.cellSize * 0.5f;
        center.z = transform.position.z;
        transform.position = center;
    }

    // true si el centro del jugador cae dentro de una celda con tile solido
    // (pared o obstaculo rompible). Usado por el watchdog para distinguir un
    // atasco real en un muro de un bloqueo por enemigo/bomba ajena.
    private bool IsInsideSolidTile()
    {
        if (sceneGrid == null)
        {
            return false;
        }

        Vector3Int cell = sceneGrid.WorldToCell(transform.position);
        if (wallTilemap != null && wallTilemap.HasTile(cell))
        {
            return true;
        }
        if (obstacleTilemap != null && obstacleTilemap.HasTile(cell))
        {
            return true;
        }
        return false;
    }

    /// <summary>
    /// Rescate anti-atasco: si el jugador queda solapado con un muro, re-ejecuta el spawn superior izquierdo.
    /// </summary>
    private void RescueFromWall()
    {
        if (sceneGrid == null || CanMoveTo(transform.position))
        {
            return;
        }

        SetTopLeftSpawn();
    }

    private void ApplySprite(Sprite nextSprite, bool flipX)
    {
        if (sr == null || nextSprite == null)
        {
            return;
        }

        sr.flipX = flipX;
        if (sr.sprite != nextSprite)
        {
            sr.sprite = nextSprite;
        }

        // Recordar la ultima direccion estatica para volver a ella al detenerse (no quedar a mitad de zancada)
        lastDirectionalSprite = nextSprite;
        lastDirectionalFlip = flipX;
    }

    private void TryPlaceBomb()
    {
        TryPlaceBombAtWorld(transform.position);
    }

    public List<Vector3> GetActiveBombPositions()

    {
        CleanupBombList();
        List<Vector3> list = new List<Vector3>();
        for (int i = 0; i < activeBombs.Count; i++)
        {
            if (activeBombs[i] != null) list.Add(activeBombs[i].transform.position);
        }
        return list;
    }

    public int GetExplosionRange()
    {
        return explosionRange;
    }


    public bool TryPlaceBombAtWorld(Vector3 worldPos, bool isEnemyBomb = false)
    {
        if (bombaSprite == null || !HasAnyExplosionVisual())
        {
            if (!warnedMissingSprites)
            {
                Debug.LogWarning("[Bomberman] Faltan sprites de bomba/explosion en bombermanScript.");
                warnedMissingSprites = true;
            }
            return false;
        }

        warnedMissingSprites = false;
        CleanupBombList();
        if (activeBombs.Count >= Mathf.Max(1, maxActiveBombs))
        {
            return false;
        }


        Vector3 cellPos = GetSnappedPosition(worldPos);
        if (IsBombAlreadyAt(cellPos))
        {
            return false;
        }

        if (!isEnemyBomb && !HasAnyOpenAdjacentTile(cellPos))
        {
            // El jugador esta encerrado en un solo tile sin salidas transitables alrededor:
            // no colocar la bomba para no cometer un suicidio forzado.
            return false;
        }

        GameObject bomb = new GameObject("Bomb");
        bomb.transform.position = new Vector3(cellPos.x, cellPos.y, transform.position.z);

        // La logica y el collider viven en la celda desde el primer frame.
        // El renderer es hijo para poder animarlo desde la mano sin mover la bomba logica.
        GameObject bombVisual = new GameObject("BombVisual");
        bombVisual.transform.SetParent(bomb.transform, false);
        SpriteRenderer bombRenderer = bombVisual.AddComponent<SpriteRenderer>();
        bombRenderer.sprite = bombaSprite;
        bombRenderer.sortingOrder = bombSortingOrder;
        float visualMultiplier = Mathf.Max(0.01f, bombScaleMultiplier);
        if (bombSizeWorldUnits > 0.01f)
        {
            FitSpriteToTile(bombRenderer, bombSizeWorldUnits);
            bomb.transform.localScale *= visualMultiplier;
        }
        else
        {
            bomb.transform.localScale = new Vector3(visualMultiplier, visualMultiplier, 1f);
        }

        CircleCollider2D bombCollider = bomb.AddComponent<CircleCollider2D>();
        bombCollider.radius = tileSize * 0.28f;
        bombCollider.isTrigger = false;

        // Registrar el collider de esta bomba para que CanMoveTo lo ignore:
        // el jugador puede salir de la celda de la bomba sin quedar atrapado.
        ownBombColliders.Add(bombCollider);

        activeBombs.Add(bomb);
        if (!isEnemyBomb)
        {
            playerBombsPlaced++;
            PlayBombPlaceAnimation(bombRenderer, bomb.transform.position);
        }
        StartCoroutine(BombRoutine(bomb, bombCollider, cellPos, isEnemyBomb));
        return true;
    }

    private void PlayBombPlaceAnimation(SpriteRenderer bombRenderer, Vector3 targetWorld)
    {
        if (!bombPlaceAnimation || visualTransform == null || bombRenderer == null) return;

        if (bombPlaceAnimationRoutine != null)
        {
            StopCoroutine(bombPlaceAnimationRoutine);
            bombPlaceAnimationRoutine = null;
            // El gesto interrumpido no llego a ejecutar su cleanup (StopCoroutine
            // no corre el resto de la coroutine): restaurar el estado aqui para
            // que el nuevo gesto parta de una pose limpia y el jugador no quede
            // pegado en un frame de gesto (ej. si maxActiveBombs > 1).
            bombPlacePlaying = false;
            visualTransform.localPosition = visualBaseLocalPosition;
            visualTransform.localRotation = visualBaseLocalRotation;
            if (bombPlacePrevSprite != null && sr != null)
            {
                sr.sprite = bombPlacePrevSprite;
                sr.flipX = bombPlacePrevFlip;
            }
        }

        bombPlaceAnimationRoutine = StartCoroutine(BombPlaceAnimationRoutine(bombRenderer, targetWorld));
    }

    /// <summary>
    /// Animacion de colocacion con el BRAZO animado de verdad (frames horneados
    /// por direccion: Sprites/BombPlaceFrames{/Frente//Atras}):
    ///  1) ALCANZAR: el brazo se inclina y la mano va al bolsillo (la bomba aun
    ///     no se ve, va dentro).
    ///  2) SACAR: la mano sale del bolsillo con la bomba (el sprite del frame ya
    ///     incluye la bomba en la mano).
    ///  3) LLEVAR AL PISO: el brazo baja la bomba rapido a la celda destino.
    ///  4) SOLTAR: el brazo vuelve a la pose neutra y la bomba REAL (renderer
    ///     del GO logico) aparece en el piso con su escala normal.
    /// Si no hay frames horneados (carpeta ausente), cae al gesto anterior
    /// (inclinacion del sprite completo + bomba animada desde la mano).
    /// </summary>
    private IEnumerator BombPlaceAnimationRoutine(SpriteRenderer bombRenderer, Vector3 targetWorld)
    {
        float duration = Mathf.Max(0.05f, bombPlaceAnimationSeconds);
        float elapsed = 0f;
        Transform bombVisual = bombRenderer.transform;
        Vector3 originalScale = bombVisual.localScale;
        int originalSorting = bombRenderer.sortingOrder;
        Vector3 floorWorld = targetWorld + Vector3.up * 0.03f;
        Quaternion originalRotation = visualTransform.localRotation;

        // Frames horneados del gesto segun la direccion actual.
        Sprite[] placeFrames = PickBombPlaceFrames();
        bool useBakedFrames = placeFrames != null && placeFrames.Length >= 5 && sr != null;

        bombPlacePrevSprite = sr != null ? sr.sprite : null;
        bombPlacePrevFlip = sr != null ? sr.flipX : false;

        bombPlacePlaying = true;

        if (useBakedFrames)
        {
            // La bomba ya viene horneada en la mano de los frames 2-3: se oculta
            // el renderer real durante el gesto y se muestra al soltar en el piso.
            bombRenderer.sortingOrder = Mathf.Max(0, (sr != null ? sr.sortingOrder : 0) - 1);
            bombRenderer.transform.localScale = originalScale * 0.01f;
        }

        while (elapsed < duration && bombVisual != null)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);

            if (useBakedFrames)
            {
                // Mapear el progreso a los 5 frames: 0=neutral, 1=alcanza,
                // 2=saca, 3=lleva al piso, 4=neutral.
                int frameIndex = Mathf.Clamp(Mathf.FloorToInt(t * 5f), 0, 4);
                Sprite frame = placeFrames[frameIndex];
                if (frame != null && (sr.sprite != frame || sr.flipX != placeFramesFlip))
                {
                    sr.sprite = frame;
                    sr.flipX = placeFramesFlip;
                }
                if (frameIndex >= 4)
                {
                    // La mano ya volvio a la pose neutra (frame 4, sin bomba):
                    // revelar la bomba REAL ya en el piso para que no haya un
                    // hueco visual entre la mano y la celda destino.
                    if (bombVisual != null)
                    {
                        bombVisual.position = floorWorld;
                        bombVisual.localScale = originalScale;
                        bombRenderer.sortingOrder = originalSorting;
                    }
                }
            }
            else
            {
                // Fallback: gesto procedural anterior (inclinacion + bomba desde
                // la mano). Se mantiene intacto por si no hay frames horneados.
                float direction = facingDir.x < -0.1f ? -1f : 1f;
                Vector3 pocketLocal = new Vector3(direction * bombHandSideOffset, bombHandLift * 0.20f, -0.04f);
                Vector3 handLocal = new Vector3(direction * bombHandSideOffset * 0.75f, bombHandLift, -0.02f);
                Vector3 pocketWorld = visualTransform.TransformPoint(pocketLocal);
                Vector3 handWorld = visualTransform.TransformPoint(handLocal);

                Vector3 bombWorld;
                float bombScale;
                float lean;
                float crouch;

                const float reachEnd = 0.30f;
                const float pullEnd = 0.55f;
                const float carryEnd = 0.85f;

                if (t < reachEnd)
                {
                    float p = Mathf.SmoothStep(0f, 1f, t / reachEnd);
                    bombWorld = pocketWorld;
                    bombScale = 0.01f;
                    lean = p;
                    crouch = p * 0.45f;
                }
                else if (t < pullEnd)
                {
                    float p = Mathf.SmoothStep(0f, 1f, (t - reachEnd) / (pullEnd - reachEnd));
                    bombWorld = Vector3.Lerp(pocketWorld, handWorld, p);
                    bombScale = Mathf.Lerp(bombHandStartScale, bombHandStartScale * 1.35f, p);
                    lean = 1f - p;
                    crouch = Mathf.Lerp(0.45f, 0f, p);
                }
                else if (t < carryEnd)
                {
                    float p = Mathf.SmoothStep(0f, 1f, (t - pullEnd) / (carryEnd - pullEnd));
                    bombWorld = Vector3.Lerp(handWorld, floorWorld, p);
                    bombScale = Mathf.Lerp(bombHandStartScale * 1.35f, 1f, p);
                    lean = 0f;
                    crouch = Mathf.Sin(p * Mathf.PI * 0.5f) * 0.9f;
                }
                else
                {
                    float p = Mathf.SmoothStep(0f, 1f, (t - carryEnd) / (1f - carryEnd));
                    bombWorld = floorWorld;
                    bombScale = 1f - Mathf.Sin(p * Mathf.PI) * 0.10f;
                    lean = 0f;
                    crouch = Mathf.Lerp(0.9f, 0f, p);
                }

                bombVisual.position = bombWorld;
                bombVisual.localScale = originalScale * bombScale;
                int playerSorting = sr != null ? sr.sortingOrder : 0;
                bombRenderer.sortingOrder = bombScale < 0.35f ? Mathf.Max(0, playerSorting - 1) : bombSortingOrder;

                visualTransform.localRotation = originalRotation * Quaternion.Euler(0f, 0f, -bombPlaceLeanDegrees * direction * lean);
                visualTransform.localPosition = visualBaseLocalPosition + Vector3.down * (crouch * bombPlaceDip);
            }

            yield return null;
        }

        if (bombVisual != null)
        {
            bombVisual.position = floorWorld;
            bombVisual.localScale = originalScale;
            bombRenderer.sortingOrder = originalSorting;
        }
        // Restaurar la pose y el sprite del personaje aunque la bomba se haya
        // destruido a mitad. El Update normal re-encarga walk/idle despues.
        visualTransform.localPosition = visualBaseLocalPosition;
        visualTransform.localRotation = originalRotation;
        if (sr != null && bombPlacePrevSprite != null)
        {
            sr.sprite = bombPlacePrevSprite;
            sr.flipX = bombPlacePrevFlip;
        }
        bombPlacePlaying = false;
        bombPlaceAnimationRoutine = null;
    }

    /// <summary>
    /// Elige el set de frames horneados del gesto segun la direccion dominante
    /// (mismo criterio que UpdateWalkFacing): horizontal usa BombPlaceFrames con
    /// flipX a la derecha, frente usa BombPlaceFramesFrente, atras usa
    /// BombPlaceFramesAtras. Devuelve null si el set no esta cargado.
    /// </summary>
    private Sprite[] PickBombPlaceFrames()
    {
        bool horizontal = Mathf.Abs(facingDir.x) >= Mathf.Abs(facingDir.y);
        if (horizontal)
        {
            placeFramesFlip = facingDir.x > 0f;
            return bombPlaceFrames;
        }
        placeFramesFlip = false;
        return facingDir.y > 0f ? bombPlaceFramesAtras : bombPlaceFramesFrente;
    }
    private bool placeFramesFlip;

    private IEnumerator BombRoutine(GameObject bomb, CircleCollider2D bombCollider, Vector3 center, bool isEnemyBomb = false)
    {
        yield return new WaitForSeconds(Mathf.Max(0.05f, bombFuseSeconds));

        // Dejar de ignorar este collider antes de destruirlo
        ownBombColliders.Remove(bombCollider);

        if (bomb != null)
        {
            Destroy(bomb);
        }

        if (!isGameOver && PlayerIsHitByExplosion(center))
        {
            ApplyDamage();
        }

        BreakObstacles(center, isEnemyBomb);
        SpawnExplosion(center);
        CleanupBombList();
    }

    private bool PlayerIsHitByExplosion(Vector3 explosionCenterWorld)
    {
        if (sceneGrid == null)
        {
            return false;
        }

        Vector3Int bombCell = sceneGrid.WorldToCell(explosionCenterWorld);
        Vector3Int playerCell = sceneGrid.WorldToCell(transform.position);

        if (playerCell == bombCell)
        {
            return true;
        }

        int range = Mathf.Max(1, explosionRange);
        if (IsCellHitInDirection(bombCell, playerCell, Vector3Int.right, range)) return true;
        if (IsCellHitInDirection(bombCell, playerCell, Vector3Int.left, range)) return true;
        if (IsCellHitInDirection(bombCell, playerCell, Vector3Int.up, range)) return true;
        if (IsCellHitInDirection(bombCell, playerCell, Vector3Int.down, range)) return true;
        return false;
    }

    private bool IsCellHitInDirection(Vector3Int origin, Vector3Int target, Vector3Int step, int range)
    {
        for (int i = 1; i <= range; i++)
        {
            Vector3Int cell = origin + step * i;

            if (wallTilemap != null && wallTilemap.HasTile(cell))
            {
                return false;
            }

            if (cell == target)
            {
                return true;
            }

            if (obstacleTilemap != null && obstacleTilemap.HasTile(cell))
            {
                return false;
            }
        }

        return false;
    }

    private void ApplyDamage()
    {
        if (isHitOverlayActive || isGameOver || isGameWon)
        {
            return;
        }

        lives = Mathf.Max(0, lives - 1);
        RefreshLivesUi();
        StartCoroutine(HitOverlayRoutine());
    }

    private void RefreshLivesUi()
    {
        if (livesHudReady && livesTextUitk != null)
        {
            livesTextUitk.text = $"Te quedan {lives} vida{(lives == 1 ? "" : "s")}";
            bool danger = lives == 1;
            if (livesChipUitk != null)
            {
                livesChipUitk.EnableInClassList("lives-chip--danger", danger);
                // Inline solo en modo fallback: con USS, las clases mandan
                if (!livesHudUssApplied)
                {
                    livesChipUitk.style.borderLeftColor = danger
                        ? new Color(1f, 0.70f, 0f, 1f)
                        : new Color(1f, 0.18f, 0.33f, 1f);
                }
            }
            livesTextUitk.EnableInClassList("lives-text--danger", danger);
            if (!livesHudUssApplied)
            {
                livesTextUitk.style.color = danger ? new Color(1f, 0.77f, 0.42f, 1f) : Color.white;
            }
            if (livesChipHeartUitk != null && !livesHudUssApplied)
            {
                livesChipHeartUitk.style.color = danger ? new Color(1f, 0.70f, 0f, 1f) : new Color(1f, 0.18f, 0.33f, 1f);
            }
            for (int i = 0; i < heartUitk.Length; i++)
            {
                if (heartUitk[i] == null)
                {
                    continue;
                }
                bool full = i < lives;
                heartUitk[i].EnableInClassList("heart--full", full);
                heartUitk[i].EnableInClassList("heart--lost", !full);
                if (!livesHudUssApplied)
                {
                    heartUitk[i].style.color = full
                        ? new Color(1f, 0.18f, 0.33f, 1f)
                        : new Color(1f, 1f, 1f, 0.14f);
                }
            }
            return;
        }

        // Fallback uGUI
        if (livesText != null)
        {
            livesText.text = $"Te quedan {lives} vida{(lives == 1 ? "" : "s")}";
        }

        for (int i = 0; i < heartImages.Count; i++)
        {
            if (heartImages[i] == null)
            {
                continue;
            }

            heartImages[i].color = i < lives ? Color.white : new Color(1f, 1f, 1f, 0.18f);
        }
    }

    private IEnumerator HitOverlayRoutine()
    {
        isHitOverlayActive = true;
        EnsureUi();

        if (livesHudReady)
        {
            ShowLostLifeBanner();
            StartCoroutine(FlashDamageUi());
            StartCoroutine(PulseHearts());
            if (damageVignetteUitk != null)
            {
                damageVignetteUitk.AddToClassList("damage-vignette--intense");
                if (!livesHudUssApplied)
                {
                    Color vi = new Color(1f, 0.12f, 0.20f, 0.32f);
                    damageVignetteUitk.style.borderLeftColor = vi;
                    damageVignetteUitk.style.borderRightColor = vi;
                    damageVignetteUitk.style.borderTopColor = new Color(1f, 0.12f, 0.20f, 0.24f);
                    damageVignetteUitk.style.borderBottomColor = new Color(1f, 0.12f, 0.20f, 0.40f);
                }
            }
        }
        else if (hitOverlay != null)
        {
            hitOverlay.gameObject.SetActive(true);
        }

        float prevScale = Time.timeScale;
        Time.timeScale = 0f;

        if (!livesHudReady)
        {
            hitOverlay.color = new Color(0f, 0f, 0f, 0.78f);
        }

        yield return StartCoroutine(AnimateMinusOne());

        yield return new WaitForSecondsRealtime(Mathf.Max(0.1f, hitOverlayPauseSeconds));

        if (lives <= 0)
        {
            yield return StartCoroutine(ShowGameOver());
            yield break;
        }

        if (livesHudReady)
        {
            HideLostLifeBanner();
            if (damageVignetteUitk != null)
            {
                damageVignetteUitk.RemoveFromClassList("damage-vignette--intense");
                if (!livesHudUssApplied)
                {
                    Color vEdge = new Color(0.55f, 0.03f, 0.10f, 0.16f);
                    damageVignetteUitk.style.borderLeftColor = vEdge;
                    damageVignetteUitk.style.borderRightColor = vEdge;
                    damageVignetteUitk.style.borderTopColor = new Color(0.55f, 0.03f, 0.10f, 0.12f);
                    damageVignetteUitk.style.borderBottomColor = new Color(0.55f, 0.03f, 0.10f, 0.22f);
                }
            }
        }
        else
        {
            hitOverlay.color = new Color(0f, 0f, 0f, 0f);
            if (hitOverlay != null)
            {
                hitOverlay.gameObject.SetActive(false);
            }
        }
        Time.timeScale = prevScale;
        isHitOverlayActive = false;
    }

    private IEnumerator AnimateMinusOne()
    {
        if (livesHudReady && minusOneUitk != null)
        {
            yield return StartCoroutine(AnimateMinusOneUiToolkit());
            yield break;
        }

        // Fallback uGUI
        if (minusOneText == null)
        {
            yield break;
        }

        RectTransform rt = minusOneText.GetComponent<RectTransform>();
        Vector2 startPos = new Vector2(40f, 0f);
        Vector2 endPos = new Vector2(-40f, 0f);
        float dur = Mathf.Max(0.05f, minusOneSlideSeconds);
        float t = 0f;

        Color startColor = new Color(1f, 0.25f, 0.25f, 1f);
        minusOneText.color = startColor;
        rt.anchoredPosition = startPos;

        while (t < dur)
        {
            t += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(t / dur);
            rt.anchoredPosition = Vector2.Lerp(startPos, endPos, u);
            yield return null;
        }

        float hold = Mathf.Max(0.1f, minusOneVisibleSeconds);
        yield return new WaitForSecondsRealtime(hold);

        float fadeDur = 0.25f;
        float fadeT = 0f;
        while (fadeT < fadeDur)
        {
            fadeT += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(fadeT / fadeDur);
            Color c = minusOneText.color;
            c.a = Mathf.Lerp(1f, 0f, u);
            minusOneText.color = c;
            yield return null;
        }

        rt.anchoredPosition = startPos;
        Color reset = minusOneText.color;
        reset.a = 0f;
        minusOneText.color = reset;
    }

    // "-1" animado con UI Toolkit (sin colisiones de nombres con el fallback)
    private IEnumerator AnimateMinusOneUiToolkit()
    {
        if (minusOneUitk == null)
        {
            yield break;
        }

        float animDur = Mathf.Max(0.05f, minusOneSlideSeconds);
        float animHold = Mathf.Max(0.1f, minusOneVisibleSeconds);
        float animFade = 0.25f;

        // Sale grande abajo-derecha y sube al centro mientras encoge
        minusOneUitk.style.opacity = 1f;
        minusOneUitk.style.translate = new UIElements.Translate(60f, 26f);
        minusOneUitk.style.scale = new UIElements.Scale(new Vector2(1.28f, 1.28f));

        float timer = 0f;
        while (timer < animDur)
        {
            timer += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(timer / animDur);
            minusOneUitk.style.translate = new UIElements.Translate(
                Mathf.Lerp(60f, -60f, u),
                Mathf.Lerp(26f, -34f, u));
            minusOneUitk.style.scale = new UIElements.Scale(new Vector2(
                Mathf.Lerp(1.28f, 1f, u),
                Mathf.Lerp(1.28f, 1f, u)));
            yield return null;
        }

        yield return new WaitForSecondsRealtime(animHold);

        float fadeT = 0f;
        while (fadeT < animFade)
        {
            fadeT += Time.unscaledDeltaTime;
            minusOneUitk.style.opacity = Mathf.Lerp(1f, 0f, Mathf.Clamp01(fadeT / animFade));
            yield return null;
        }

        minusOneUitk.style.opacity = 0f;
        minusOneUitk.style.translate = new UIElements.Translate(0f, 0f);
        minusOneUitk.style.scale = new UIElements.Scale(new Vector2(1f, 1f));
    }

    private IEnumerator ShowGameOver()
    {
        EnsureUi();
        isGameOver = true;

        if (isEndlessMode)
        {
            if (endlessCurrentLevel > endlessMaxRecord)
            {
                endlessMaxRecord = endlessCurrentLevel;
                PlayerPrefs.SetInt("EndlessMaxRecord", endlessMaxRecord);
                PlayerPrefs.Save();
            }
        }

        Time.timeScale = 0f;
        if (hitOverlay != null)
        {
            hitOverlay.color = new Color(0f, 0f, 0f, 0f);
            hitOverlay.gameObject.SetActive(false);
        }
        if (livesHudReady)
        {
            HideLostLifeBanner();
            if (damageFlashUitk != null) damageFlashUitk.style.opacity = 0f;
            if (damageVignetteUitk != null) damageVignetteUitk.RemoveFromClassList("damage-vignette--intense");
        }
        // El HUD de vidas no debe translucirse bajo el overlay de fin de partida
        SetLivesHudActive(false);

        // Fin de partida con UI Toolkit (GameOverPanel.uxml/.uss)
        if (CreateGameOverUiToolkit(false))
        {
            if (gameOverRoot != null) gameOverRoot.gameObject.SetActive(false);
            if (uiCanvas != null) uiCanvas.gameObject.SetActive(false);
            yield break;
        }

        // ===== Fallback: UI legacy (uGUI) =====
        if (gameOverRoot != null)
        {
            gameOverRoot.gameObject.SetActive(true);
            gameOverRoot.SetAsLastSibling();
            Image bg = gameOverRoot.GetComponent<Image>();
            if (bg != null) bg.color = new Color(0.1f, 0f, 0f, 0.88f);
        }

        if (gameOverTitle != null)
        {
            gameOverTitle.gameObject.SetActive(true);
            gameOverTitle.enabled = true;
            gameOverTitle.color = new Color(1f, 0.3f, 0.3f, 1f);
            if (isEndlessMode)
            {
                gameOverTitle.text = $"FIN DEL JUEGO\n<size=26>Llegaste hasta el Nivel {endlessCurrentLevel}</size>";
            }
            else
            {
                gameOverTitle.text = "FIN DEL JUEGO";
            }
        }

        if (restartButton != null)
        {
            restartButton.gameObject.SetActive(true);
            restartButton.onClick.RemoveAllListeners();
            restartButton.onClick.AddListener(RestartScene);
            Image btnImg = restartButton.GetComponent<Image>();
            if (btnImg != null) btnImg.color = new Color(0.5f, 0.1f, 0.1f, 0.85f);
        }
        if (restartButtonText != null)
        {
            restartButtonText.gameObject.SetActive(true);
            restartButtonText.enabled = true;
            restartButtonText.text = "Reiniciar";
            restartButtonText.color = new Color(1f, 1f, 1f, 1f);
            restartButtonText.transform.SetAsLastSibling();
        }

        if (menuButton != null)
        {
            menuButton.gameObject.SetActive(true);
            menuButton.onClick.RemoveAllListeners();
            menuButton.onClick.AddListener(GoToMenu);
        }
        if (menuButtonText != null) menuButtonText.gameObject.SetActive(true);

        RectTransform titleRt = gameOverTitle != null ? gameOverTitle.GetComponent<RectTransform>() : null;
        RectTransform buttonRt = restartButton != null ? restartButton.GetComponent<RectTransform>() : null;
        RectTransform menuRt = menuButton != null ? menuButton.GetComponent<RectTransform>() : null;
        if (titleRt != null && buttonRt != null)
        {
            titleRt.anchorMin = titleRt.anchorMax = new Vector2(0.5f, 0.5f);
            titleRt.sizeDelta = new Vector2(620f, 80f);
            titleRt.anchoredPosition = new Vector2(0f, 150f);
            buttonRt.anchorMin = buttonRt.anchorMax = new Vector2(0.5f, 0.5f);
            buttonRt.sizeDelta = new Vector2(360f, 54f);
            buttonRt.anchoredPosition = new Vector2(0f, -10f);
            if (menuRt != null)
            {
                menuRt.anchorMin = menuRt.anchorMax = new Vector2(0.5f, 0.5f);
                menuRt.sizeDelta = new Vector2(300f, 46f);
                menuRt.anchoredPosition = new Vector2(0f, -82f);
            }
        }
    }

    private void BreakObstacles(Vector3 explosionCenterWorld, bool isEnemyBomb = false)
    {
        if (sceneGrid == null)
        {
            return;
        }

        CacheTilemaps();
        
        List<Vector3Int> explosionCells = new List<Vector3Int>();
        int range = Mathf.Max(1, explosionRange);
        Vector3Int centerCell = sceneGrid.WorldToCell(explosionCenterWorld);
        
        explosionCells.Add(centerCell);

        BreakObstaclesInDirection(centerCell, Vector3Int.right, range, explosionCells);
        BreakObstaclesInDirection(centerCell, Vector3Int.left, range, explosionCells);
        BreakObstaclesInDirection(centerCell, Vector3Int.up, range, explosionCells);
        BreakObstaclesInDirection(centerCell, Vector3Int.down, range, explosionCells);

        // Las bombas de enemigos NO deben matar a otros enemigos,
        // solo las bombas del jugador activan CheckExplosionHits.
        if (enemySpawner != null && !isEnemyBomb)
        {
            enemySpawner.CheckExplosionHits(explosionCells);
        }
    }

    private void BreakObstaclesInDirection(Vector3Int centerCell, Vector3Int step, int range, List<Vector3Int> explosionCells)
    {
        for (int i = 1; i <= range; i++)
        {
            Vector3Int cell = centerCell + step * i;

            if (wallTilemap != null && wallTilemap.HasTile(cell))
            {
                return;
            }

            explosionCells.Add(cell);

            if (obstacleTilemap != null && obstacleTilemap.HasTile(cell))
            {
                obstacleTilemap.SetTile(cell, null);

                if (cell == doorCell && !isDoorRevealed)
                {
                    isDoorRevealed = true;
                    if (doorGo != null) doorGo.SetActive(true);
                }

                if (floorTilemap != null && !floorTilemap.HasTile(cell) && cachedFloorTile != null)
                {
                    floorTilemap.SetTile(cell, cachedFloorTile);
                }
                return;
            }
        }
    }

    public void OnAllEnemiesDefeated()
    {
        isDoorOpen = true;
        if (doorRenderer != null)
        {
            doorRenderer.sprite = puertaAbiertaSprite;
        }
    }

    private static TileBase FindAnyTile(Tilemap map)
    {
        if (map == null)
        {
            return null;
        }

        BoundsInt bounds = map.cellBounds;
        for (int y = bounds.yMin; y < bounds.yMax; y++)
        {
            for (int x = bounds.xMin; x < bounds.xMax; x++)
            {
                Vector3Int cell = new Vector3Int(x, y, 0);
                TileBase t = map.GetTile(cell);
                if (t != null)
                {
                    return t;
                }
            }
        }

        return null;
    }

    private void SpawnExplosion(Vector3 center)
    {
        GameObject explosionRoot = new GameObject("Explosion");
        explosionRoot.transform.position = new Vector3(
            center.x + explosionCenterOffset.x,
            center.y + explosionCenterOffset.y,
            transform.position.z);

        List<AnimatedBeamTarget> targets = new List<AnimatedBeamTarget>(8);
        CreateCenterCross(explosionRoot.transform, targets);
        SpawnExplosionArm(explosionRoot.transform, center, Vector2.right, true, targets);
        SpawnExplosionArm(explosionRoot.transform, center, Vector2.left, true, targets);
        SpawnExplosionArm(explosionRoot.transform, center, Vector2.up, false, targets);
        SpawnExplosionArm(explosionRoot.transform, center, Vector2.down, false, targets);

        StartCoroutine(AnimateAndDisposeExplosion(explosionRoot, targets));
    }

    private IEnumerator AnimateAndDisposeExplosion(GameObject root, List<AnimatedBeamTarget> targets)
    {
        float totalDuration = Mathf.Max(0.05f, explosionDuration);
        float elapsed = 0f;
        float frameClock = 0f;

        List<Vector3> initialScales = new List<Vector3>(targets.Count);
        for (int i = 0; i < targets.Count; i++)
        {
            initialScales.Add(targets[i].Transform != null ? targets[i].Transform.localScale : Vector3.one);
        }

        while (elapsed < totalDuration)
        {
            elapsed += Time.deltaTime;
            frameClock += Time.deltaTime;
            int frameIndex = Mathf.FloorToInt(frameClock * Mathf.Max(1f, explosionAnimFps));
            float progress = Mathf.Clamp01(elapsed / totalDuration);

            // Curva de escala (expansión rápida e inestabilidad)
            float scaleMultiplier = progress < 0.2f
                ? Mathf.Lerp(0.3f, 1.25f, progress / 0.2f)
                : Mathf.Lerp(1.25f, 0.7f, (progress - 0.2f) / 0.8f);

            // Pulsaciones eléctricas
            float pulse = 1f + Mathf.Sin(elapsed * 45f) * 0.12f + (UnityEngine.Random.value - 0.5f) * 0.08f;

            // Fade de opacidad hacia el final
            float alpha = progress > 0.6f ? Mathf.Lerp(1f, 0f, (progress - 0.6f) / 0.4f) : 1f;

            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i].Renderer == null) continue;

                Vector3 baseScale = initialScales[i];
                targets[i].Transform.localScale = new Vector3(
                    baseScale.x * scaleMultiplier * pulse,
                    baseScale.y * (1f + Mathf.Cos(elapsed * 30f) * 0.05f),
                    1f
                );

                Color c = targets[i].Renderer.color;
                c.a = alpha;
                targets[i].Renderer.color = c;

                // Intercambio de frames del spritesheet (beam-new). Con
                // beam-reworked los arrays estan vacios: no hace nada.
                targets[i].ApplyFrame(frameIndex);
            }

            yield return null;
        }

        if (root != null)
        {
            Destroy(root);
        }
    }

    private void CreateCenterCross(Transform root, List<AnimatedBeamTarget> targets)
    {
        Sprite[] centerFrames = GetCenterFrames();
        Sprite fallbackCenter = centerFrames.Length > 0 ? centerFrames[0] : GetFallbackCenterSprite();
        Vector2 centerOffset = centerSpriteLocalOffset + new Vector2(0f, centerExtraUpNudge);
        AnimatedBeamTarget center = CreateExplosionArmRenderer(root, centerOffset, fallbackCenter, false, tileSize, centerFrames);
        if (center.IsValid)
        {
            targets.Add(center);
        }
    }

    private void SpawnExplosionArm(Transform root, Vector3 center, Vector2 dir, bool horizontal, List<AnimatedBeamTarget> targets)
    {
        float reachDistance = GetReachDistance(center, dir);
        if (reachDistance <= 0.001f)
        {
            return;
        }

        // Hacemos que el brazo nazca pegado (o superpuesto) al centro.
        float overlapNorm;
        if (horizontal)
        {
            overlapNorm = beamCenterOverlapHorizontal;
        }
        else
        {
            overlapNorm = dir.y > 0f ? beamCenterOverlapUp : beamCenterOverlapDown;
            if (overlapNorm <= 0f)
            {
                overlapNorm = beamCenterOverlapVertical;
            }
        }
        float overlap = Mathf.Max(0f, overlapNorm) * tileSize;
        float start = -overlap;
        float end = reachDistance;
        float targetLength = Mathf.Max(0.01f, end - start);
        float mid = (start + end) * 0.5f;
        Vector2 offset = dir.normalized * mid + GetPerDirectionBeamOffset(dir);
        if (!horizontal)
        {
            // Empuja los rayos verticales hacia el centro para que queden visualmente pegados.
            offset += (-dir.normalized) * Mathf.Max(0f, verticalInwardNudge);
        }
        // Frames del spritesheet para la orientacion de este brazo (beam-new).
        Sprite[] frames = horizontal ? GetHorizontalFrames() : GetVerticalFrames();
        // Sprite estatico de la orientacion (beam-reworked, el reemplazo).
        Sprite staticSprite = horizontal ? beamHorizontalSprite : beamVerticalSprite;
        Sprite fallback = staticSprite != null ? staticSprite : GetFallbackCenterSprite();

        Sprite baseSprite = staticSprite != null ? staticSprite : (frames.Length > 0 ? frames[0] : fallback);
        Sprite[] activeFrames = (staticSprite != null && beamHorizontalSprite == beamVerticalSprite) ? Array.Empty<Sprite>() : frames;
        // Sin flips: las rotaciones puras (der -90, izq +90, arr 0, aba 180)
        // ya espejan el rayo en las 4 direcciones y la cruz queda simetrica.
        // (flipX/flipY por direccion rompian la simetria: el brazo de abajo
        // quedaba invertido extremo a extremo respecto al de arriba).
        bool flipX = false;
        bool flipY = false;
        AnimatedBeamTarget arm = CreateExplosionArmRenderer(root, offset, baseSprite, horizontal, targetLength, activeFrames, dir, flipX, flipY);
        if (arm.IsValid)
        {
            targets.Add(arm);
        }
    }

    private Vector2 GetPerDirectionBeamOffset(Vector2 dir)
    {
        if (Mathf.Abs(dir.x) > Mathf.Abs(dir.y))
        {
            return dir.x >= 0f ? beamOffsetRight : beamOffsetLeft;
        }

        return dir.y >= 0f ? beamOffsetUp : beamOffsetDown;
    }

    private AnimatedBeamTarget CreateExplosionArmRenderer(
        Transform root,
        Vector2 localOffset,
        Sprite sprite,
        bool horizontal,
        float targetLength,
        Sprite[] frames,
        Vector2 dir = default,
        bool flipX = false,
        bool flipY = false)
    {
        if (sprite == null)
        {
            return default;
        }

        GameObject beam = new GameObject("Beam");
        beam.transform.SetParent(root, false);
        beam.transform.localPosition = new Vector3(localOffset.x, localOffset.y, 0f);

        SpriteRenderer renderer = beam.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.sortingOrder = explosionSortingOrder;
        renderer.flipX = flipX;
        renderer.flipY = flipY;

        float angle = 0f;
        if (dir == Vector2.right) angle = -90f;
        else if (dir == Vector2.left) angle = 90f;
        else if (dir == Vector2.down) angle = 180f;
        else if (dir == Vector2.up) angle = 0f;

        beam.transform.localRotation = Quaternion.Euler(0f, 0f, angle);

        // La textura del rayo (beam-reworked) es vertical (alto > ancho).
        // scaleY estira a lo largo de la direccion del rayo (targetLength).
        // scaleX controla el grosor del rayo (tileSize).
        Vector2 nativeSize = sprite.bounds.size;
        float baseWidth = Mathf.Max(0.0001f, nativeSize.x);
        float baseHeight = Mathf.Max(0.0001f, nativeSize.y);
        float scaleX = tileSize / baseWidth;
        float scaleY = targetLength / baseHeight;

        beam.transform.localScale = new Vector3(scaleX, scaleY, 1f);
        return new AnimatedBeamTarget(renderer, frames);
    }

    private float GetReachDistance(Vector3 center, Vector2 dir)
    {
        float maxDistance = Mathf.Max(1, explosionRange) * tileSize;
        RaycastHit2D[] hits = Physics2D.RaycastAll(center, dir.normalized, maxDistance, explosionStopMask);
        float bestDistance = maxDistance;

        for (int i = 0; i < hits.Length; i++)
        {
            RaycastHit2D hit = hits[i];
            if (hit.collider == null || hit.collider.isTrigger || IsOwnCollider(hit.collider))
            {
                continue;
            }

            if (hit.distance < bestDistance)
            {
                bestDistance = hit.distance;
            }
        }

        if (bestDistance >= maxDistance - 0.0001f)
        {
            return maxDistance;
        }

        float clipped = Mathf.Max(minVisibleCutRay * tileSize, bestDistance - (tileSize * 0.05f));
        return Mathf.Clamp(clipped, 0f, maxDistance);
    }

    private bool IsOwnCollider(Collider2D hit)
    {
        if (ownColliders == null)
        {
            return false;
        }

        for (int i = 0; i < ownColliders.Length; i++)
        {
            if (ownColliders[i] == hit)
            {
                return true;
            }
        }

        return false;
    }

    private Vector3 GetSnappedPosition(Vector3 source)
    {
        if (sceneGrid != null)
        {
            Vector3Int cell = sceneGrid.WorldToCell(source);
            Vector3 cellOrigin = sceneGrid.CellToWorld(cell);
            Vector3 centered = cellOrigin + new Vector3(sceneGrid.cellSize.x * 0.5f, sceneGrid.cellSize.y * 0.5f, 0f);
            centered.z = source.z;
            return centered;
        }

        return new Vector3(
            Mathf.Round(source.x / tileSize) * tileSize,
            Mathf.Round(source.y / tileSize) * tileSize,
            source.z);
    }

    private bool IsBombAlreadyAt(Vector3 worldPos)
    {
        for (int i = 0; i < activeBombs.Count; i++)
        {
            GameObject bomb = activeBombs[i];
            if (bomb == null)
            {
                continue;
            }

            Vector3 delta = bomb.transform.position - worldPos;
            if (delta.sqrMagnitude <= (tileSize * tileSize * 0.15f))
            {
                return true;
            }
        }

        return false;
    }

    private void CleanupBombList()
    {
        for (int i = activeBombs.Count - 1; i >= 0; i--)
        {
            if (activeBombs[i] == null)
            {
                activeBombs.RemoveAt(i);
            }
        }
    }

    private static void FitSpriteToTile(SpriteRenderer renderer, float tileSizeValue)
    {
        if (renderer == null || renderer.sprite == null)
        {
            return;
        }

        Bounds b = renderer.sprite.bounds;
        float maxSide = Mathf.Max(0.0001f, Mathf.Max(b.size.x, b.size.y));
        float uniformScale = tileSizeValue / maxSide;
        renderer.transform.localScale = new Vector3(uniformScale, uniformScale, 1f);
    }

    private bool HasAnyExplosionVisual()
    {
        return GetCenterFrames().Length > 0
            || GetHorizontalFrames().Length > 0
            || GetVerticalFrames().Length > 0
            || (beamHorizontalSprite != null && beamVerticalSprite != null);
    }

    private Sprite[] GetCenterFrames()
    {
        return GetValidFrames(beamCenterFrames);
    }

    private Sprite[] GetHorizontalFrames()
    {
        return GetValidFrames(beamHorizontalFrames);
    }

    private Sprite[] GetVerticalFrames()
    {
        return GetValidFrames(beamVerticalFrames);
    }

    private static Sprite[] GetValidFrames(Sprite[] source)
    {
        if (source == null || source.Length == 0)
        {
            return Array.Empty<Sprite>();
        }

        List<Sprite> valid = new List<Sprite>(source.Length);
        for (int i = 0; i < source.Length; i++)
        {
            if (source[i] != null)
            {
                valid.Add(source[i]);
            }
        }
        return valid.Count == 0 ? Array.Empty<Sprite>() : valid.ToArray();
    }

    private Sprite GetFallbackCenterSprite()
    {
        if (beamHorizontalSprite != null)
        {
            return beamHorizontalSprite;
        }
        if (beamVerticalSprite != null)
        {
            return beamVerticalSprite;
        }
        return null;
    }

#if UNITY_EDITOR
    private void TryBuildExplosionFramesFromSheetEditor()
    {
        if (beamSheetReference == null)
        {
            return;
        }

        string path = AssetDatabase.GetAssetPath(beamSheetReference);
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        UnityEngine.Object[] all = AssetDatabase.LoadAllAssetsAtPath(path);
        List<Sprite> sprites = new List<Sprite>();
        for (int i = 0; i < all.Length; i++)
        {
            Sprite s = all[i] as Sprite;
            if (s != null)
            {
                sprites.Add(s);
            }
        }

        if (sprites.Count < 21)
        {
            return;
        }

        sprites.Sort((a, b) =>
        {
            Rect ra = a.rect;
            Rect rb = b.rect;
            int rowCmp = rb.y.CompareTo(ra.y);
            if (rowCmp != 0)
            {
                return rowCmp;
            }
            return ra.x.CompareTo(rb.x);
        });

        int cols = sprites.Count / 3;
        if (cols < 1)
        {
            return;
        }

        Sprite[] center = sprites.GetRange(0, cols).ToArray();
        Sprite[] horizontal = sprites.GetRange(cols, cols).ToArray();
        Sprite[] vertical = sprites.GetRange(cols * 2, cols).ToArray();

        bool changed = !SameSpriteArray(beamCenterFrames, center)
            || !SameSpriteArray(beamHorizontalFrames, horizontal)
            || !SameSpriteArray(beamVerticalFrames, vertical);

        if (!changed)
        {
            return;
        }

        beamCenterFrames = center;
        beamHorizontalFrames = horizontal;
        beamVerticalFrames = vertical;

        if (beamHorizontalSprite == null && beamHorizontalFrames.Length > 0)
        {
            beamHorizontalSprite = beamHorizontalFrames[0];
        }
        if (beamVerticalSprite == null && beamVerticalFrames.Length > 0)
        {
            beamVerticalSprite = beamVerticalFrames[0];
        }

        EditorUtility.SetDirty(this);
    }

    private static bool SameSpriteArray(Sprite[] a, Sprite[] b)
    {
        int lenA = a == null ? 0 : a.Length;
        int lenB = b == null ? 0 : b.Length;
        if (lenA != lenB)
        {
            return false;
        }

        for (int i = 0; i < lenA; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }

        return true;
    }
#endif

    private readonly struct AnimatedBeamTarget
    {
        public readonly SpriteRenderer Renderer;
        private readonly Sprite[] frames;

        public AnimatedBeamTarget(SpriteRenderer renderer, Sprite[] frames)
        {
            this.Renderer = renderer;
            this.frames = frames;
        }

        public bool IsValid => Renderer != null;
        public Transform Transform => Renderer != null ? Renderer.transform : null;

        public void ApplyFrame(int frameIndex)
        {
            if (Renderer == null)
            {
                return;
            }

            if (frames == null || frames.Length == 0)
            {
                return;
            }

            int safeIndex = frameIndex % frames.Length;
            if (safeIndex < 0)
            {
                safeIndex += frames.Length;
            }

            Sprite next = frames[safeIndex];
            if (next != null && Renderer.sprite != next)
            {
                Renderer.sprite = next;
            }
        }
    }

    private void TryAutoAssignBombSpritesEditor()
    {
#if UNITY_EDITOR
        if (bombaSprite == null)
        {
            bombaSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/bomba.png");
        }

        Sprite reworkedBeam = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/beam-reworked.png");
        if (reworkedBeam != null)
        {
            beamHorizontalSprite = reworkedBeam;
            beamVerticalSprite = reworkedBeam;
        }

        if (beamSheetReference == null)
        {
            beamSheetReference = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/beam-new.png");
        }

        // Si existe spritesheet nuevo, priorizarlo siempre sobre assets antiguos.
        TryBuildExplosionFramesFromSheetEditor();
        if (beamCenterFrames != null && beamCenterFrames.Length > 0 && beamCenterFrames[0] != null)
        {
            // Centro fallback visual, por si faltan arrays en runtime.
            if (beamHorizontalSprite == null) beamHorizontalSprite = beamCenterFrames[0];
        }

        // Fallback antiguo solo si no hay sheet/frames.
        if (beamHorizontalSprite == null)
        {
            beamHorizontalSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/beamH.png");
        }
        if (beamVerticalSprite == null)
        {
            beamVerticalSprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/beamV.png");
        }
#endif
    }

    private void TryAutoAssignEnemySpritesEditor()
    {
#if UNITY_EDITOR
        if (enemigoFrente == null)
        {
            enemigoFrente = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/enemigo frente.png");
        }
        if (enemigoAtras == null)
        {
            enemigoAtras = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/enemigo atras.png");
        }
        if (enemigoDerecha == null)
        {
            enemigoDerecha = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/enemigo derecha.png");
        }
        if (enemigoIzquierda == null)
        {
            enemigoIzquierda = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/enemigo izquierda.png");
        }
#endif
    }

    // ============================================================
    
    // ============================================================
    // METODOS AUXILIARES Y DE CONTROL UI / ESCENA / DIFICULTAD
    // ============================================================
    private static UIElements.VisualElement FindByName(UIElements.VisualElement el, string name)
    {
        if (el == null) return null;
        if (el.name == name) return el;
        foreach (UIElements.VisualElement child in el.Children())
        {
            UIElements.VisualElement found = FindByName(child, name);
            if (found != null) return found;
        }
        return null;
    }

    private static void ApplyFontToTexts(UIElements.VisualElement el, Font font)
    {
        if (el == null) return;
        if (el is UIElements.TextElement text)
        {
            text.style.unityFont = font;
        }
        foreach (UIElements.VisualElement child in el.Children())
        {
            ApplyFontToTexts(child, font);
        }
    }

    private void CacheTilemaps()
    {
        if (sceneGrid == null) sceneGrid = FindFirstObjectByType<Grid>();

        // Busqueda por nombre exacto (nombres reales de la escena).
        if (floorTilemap == null)
        {
            GameObject floorGo = GameObject.Find("TilemapPiso");
            if (floorGo != null) floorTilemap = floorGo.GetComponent<Tilemap>();
        }
        if (wallTilemap == null)
        {
            GameObject wallGo = GameObject.Find("TilemapPared");
            if (wallGo != null) wallTilemap = wallGo.GetComponent<Tilemap>();
        }
        if (obstacleTilemap == null)
        {
            GameObject obstacleGo = GameObject.Find("TilemapObstaculo");
            if (obstacleGo != null) obstacleTilemap = obstacleGo.GetComponent<Tilemap>();
        }

        // Fallback por subcadena si los GameObjects se llaman distinto.
        if (floorTilemap == null || wallTilemap == null || obstacleTilemap == null)
        {
            UnityEngine.Tilemaps.Tilemap[] tms = FindObjectsByType<UnityEngine.Tilemaps.Tilemap>(UnityEngine.FindObjectsSortMode.None);
            foreach (UnityEngine.Tilemaps.Tilemap tm in tms)
            {
                if (tm == null || tm.name == null) continue;
                string n = tm.name.ToLower();
                if (floorTilemap == null && (n.Contains("piso") || n.Contains("floor") || n.Contains("suelo"))) floorTilemap = tm;
                if (wallTilemap == null && (n.Contains("pared") || n.Contains("wall") || n.Contains("muro") || n.Contains("solido") || n.Contains("bloque"))) wallTilemap = tm;
                if (obstacleTilemap == null && (n.Contains("obstac") || n.Contains("break") || n.Contains("destru"))) obstacleTilemap = tm;
            }
        }

        if (cachedFloorTile == null)
        {
            cachedFloorTile = FindAnyTile(floorTilemap);
        }
    }

    private void DestroyGameOverUi()
    {
        if (gameOverUiGo != null)
        {
            Destroy(gameOverUiGo);
            gameOverUiGo = null;
        }
        if (uiCanvas != null) uiCanvas.gameObject.SetActive(true);
        SetLivesHudActive(true);
    }

    /// <summary>
    /// Carga en runtime los frames idle/walk de las 4 direcciones cuando el
    /// Inspector no los tiene asignados (Assets/Sprites/IdleFrames, etc.).
    /// Sin estos frames, PlayIdleFrames no puede animar al personaje quieto.
    /// </summary>
    private void TryAssignWalkFrames()
    {
        if (walkFramesReady)
        {
            return;
        }

        if (idleFrames == null || idleFrames.Length == 0)
            idleFrames = LoadFramesFromFolder("Sprites/IdleFrames");
        if (idleFramesFrente == null || idleFramesFrente.Length == 0)
            idleFramesFrente = LoadFramesFromFolder("Sprites/IdleFramesFrente");
        if (idleFramesAtras == null || idleFramesAtras.Length == 0)
            idleFramesAtras = LoadFramesFromFolder("Sprites/IdleFramesAtras");
        if (walkFramesFrente == null || walkFramesFrente.Length == 0)
            walkFramesFrente = LoadFramesFromFolder("Sprites/WalkFramesFrente");
        if (walkFramesAtras == null || walkFramesAtras.Length == 0)
            walkFramesAtras = LoadFramesFromFolder("Sprites/WalkFramesAtras");
        // Frames horneados del gesto de colocar bomba (brazo que saca la bomba
        // del bolsillo): 5 frames por direccion (0=neutral, 1=alcanza, 2=saca,
        // 3=lleva al piso, 4=neutral). Se cargan solos desde Sprites/BombPlaceFrames*.
        if (bombPlaceFrames == null || bombPlaceFrames.Length == 0)
            bombPlaceFrames = LoadFramesFromFolder("Sprites/BombPlaceFrames");
        if (bombPlaceFramesFrente == null || bombPlaceFramesFrente.Length == 0)
            bombPlaceFramesFrente = LoadFramesFromFolder("Sprites/BombPlaceFramesFrente");
        if (bombPlaceFramesAtras == null || bombPlaceFramesAtras.Length == 0)
            bombPlaceFramesAtras = LoadFramesFromFolder("Sprites/BombPlaceFramesAtras");

        walkFramesReady =
            (idleFrames != null && idleFrames.Length > 0) ||
            (idleFramesFrente != null && idleFramesFrente.Length > 0) ||
            (idleFramesAtras != null && idleFramesAtras.Length > 0) ||
            (walkFramesFrente != null && walkFramesFrente.Length > 0) ||
            (walkFramesAtras != null && walkFramesAtras.Length > 0);
    }

    /// <summary>
    /// Carga todas las PNG de una carpeta de Assets ordenadas por nombre
    /// (misma convencion que LoadSpriteFromFile).
    /// </summary>
    private Sprite[] LoadFramesFromFolder(string folderPath)
    {
        try
        {
            string fullDir = System.IO.Path.Combine(Application.dataPath, folderPath);
            if (!System.IO.Directory.Exists(fullDir))
            {
                return null;
            }

            string[] files = System.IO.Directory.GetFiles(fullDir, "*.png");
            if (files.Length == 0)
            {
                return null;
            }

            System.Array.Sort(files);
            List<Sprite> sprites = new List<Sprite>();
            foreach (string file in files)
            {
                byte[] bytes = System.IO.File.ReadAllBytes(file);
                Texture2D tex = new Texture2D(2, 2);
                if (tex.LoadImage(bytes))
                {
                    tex.filterMode = FilterMode.Bilinear;
                    sprites.Add(Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 16f));
                }
            }
            return sprites.Count > 0 ? sprites.ToArray() : null;
        }
        catch (Exception ex)
        {
            Debug.LogError("Error cargando frames desde " + folderPath + ": " + ex.Message);
            return null;
        }
    }

    private void SetupEnemySpawnerOnly() { SetupEnemySpawner(); }

    private void SetupEnemySpawner()
    {
        if (!spawnEnemies)
        {
            return;
        }

        CacheTilemaps();

        if (enemySpawner == null)
        {
            enemySpawner = FindFirstObjectByType<EnemySpawner>();
        }

        if (enemySpawner == null)
        {
            GameObject go = new GameObject("EnemySpawner");
            enemySpawner = go.AddComponent<EnemySpawner>();
        }

        LayerMask maskToUse = enemyBlockingMask;
        if (maskToUse.value == ~0)
        {
            maskToUse = bloqueoMask;
        }

        enemySpawner.Configure(
            sceneGrid,
            floorTilemap,
            wallTilemap,
            obstacleTilemap,
            tileSize,
            maskToUse,
            enemigoFrente,
            enemigoAtras,
            enemigoDerecha,
            enemigoIzquierda);
    }

    /// <summary>
    /// El Modo Endless escala la dificultad con el nivel: mas enemigos,
    /// mas rapidos, mejor IA y bombas a partir del nivel 3.
    /// </summary>
    private void ApplyEndlessLevelDifficulty()
    {
        SetupEnemySpawner();
        if (enemySpawner == null)
        {
            return;
        }

        int level = Mathf.Max(1, endlessCurrentLevel);
        int count = Mathf.Min(2 + level, 10);
        float speed = Mathf.Min(2.2f + level * 0.35f, 5.8f);
        float decision = Mathf.Max(0.9f - level * 0.06f, 0.2f);
        float chase = Mathf.Min(0.2f + level * 0.08f, 0.95f);
        bool bombs = level >= 3;
        float cooldown = Mathf.Max(1.2f, 4.5f - level * 0.35f);
        float dodge = Mathf.Min(0.5f, level * 0.06f);

        enemySpawner.ConfigureDifficulty(count, speed, decision, chase, bombs, cooldown, 0.45f, 2.5f, dodge);
    }

    public void RestartScene()
    {
        Time.timeScale = 1f;
        UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex);
    }

    public void GoToMenu()
    {
        Time.timeScale = 1f;
        UnityEngine.SceneManagement.SceneManager.LoadScene(0);
    }

    private void ContinueEndless()
    {
        Time.timeScale = 1f;
        endlessCurrentLevel++;
        // Marca para que el Awake de la escena recargada no vuelva a mostrar
        // el selector de dificultad y reanude el nivel actual de Endless.
        endlessContinuePending = true;
        UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex);
    }

    private void SelectDifficulty(int mode)
    {
        if (difficultyUiGo != null)
        {
            Destroy(difficultyUiGo);
            difficultyUiGo = null;
        }
        if (mode == 4)
        {
            isEndlessMode = true;
            endlessCurrentLevel = 1;
            ApplyEndlessLevelDifficulty();
            if (enemySpawner != null) enemySpawner.StartSpawning();
        }
        else
        {
            isEndlessMode = false;
            if (mode == 0) { lives = 5; }
            else if (mode == 1) { lives = 3; }
            else if (mode == 2) { lives = 2; }
            else if (mode == 3) { lives = 1; }

            if (enemySpawner != null)
            {
                // La misma configuracion que prometen los badges del panel
                // (2/4/6/8 enemigos) + el comportamiento IA de cada dificultad
                // (esquiva de bombas en Hardcore, etc.).
                AIDifficulty aiDiff = mode == 0 ? AIDifficulty.Easy
                    : mode == 1 ? AIDifficulty.Normal
                    : mode == 2 ? AIDifficulty.Hard
                    : AIDifficulty.Hardcore;
                enemySpawner.SetDifficulty(aiDiff);
                enemySpawner.SetInitialEnemies(mode == 0 ? 2 : mode == 1 ? 4 : mode == 2 ? 6 : 8);
                enemySpawner.StartSpawning();
            }
        }
        RefreshLivesUi();
        Time.timeScale = 1f;
    }

    private IEnumerator AnimateRainbowBorder(UIElements.VisualElement border)
    {
        if (border == null) yield break;
        float t = 0f;
        while (border != null && border.panel != null)
        {
            t += Time.unscaledDeltaTime * 1.4f;
            float p = (Mathf.Sin(t) + 1f) * 0.5f;
            border.style.scale = new UIElements.Scale(new Vector2(1f + 0.01f * p, 1f + 0.01f * p));
            yield return null;
        }
    }
        private IEnumerator StaggerIn(System.Collections.Generic.List<UIElements.VisualElement> list)
    {
        yield return new WaitForSecondsRealtime(0.02f);
        if (list != null)
        {
            foreach (UIElements.VisualElement el in list)
            {
                if (el != null)
                {
                    el.AddToClassList("show");
                    el.style.opacity = 1f;
                }
            }
        }
    }
    private IEnumerator PulseHardcore(UIElements.VisualElement el)
    {
        if (el == null) yield break;
        float t = 0f;
        while (el != null && el.panel != null)
        {
            t += Time.unscaledDeltaTime * 3.5f;
            float p = (Mathf.Sin(t) + 1f) * 0.5f;
            el.style.opacity = 0.9f + 0.1f * p;
            yield return null;
        }
    }
    private IEnumerator PulseEndlessRecord(UIElements.VisualElement el)
    {
        if (el == null) yield break;
        float t = 0f;
        while (el != null && el.panel != null)
        {
            t += Time.unscaledDeltaTime * 2.2f;
            float p = (Mathf.Sin(t) + 1f) * 0.5f;
            el.style.opacity = 0.82f + 0.18f * p;
            yield return null;
        }
    }
    private static void ApplyLivesHudInlineFallback(UIElements.VisualElement root) { }

    /// <summary>
    /// Fallback inline cuando GameOverPanel.uss no se pudo cargar/aplicar:
    /// replica el diseno oscuro con acento (rojo en derrota, morado en
    /// nivel completado) para que el panel NUNCA se vea sin estilo.
    /// </summary>
    private static void ApplyGameOverInlineFallback(UIElements.VisualElement root, bool isLevelClear)
    {
        if (root == null) return;

        Color accent = isLevelClear ? new Color(0.70f, 0.53f, 1f) : new Color(1f, 0.18f, 0.33f);
        Color accentBright = isLevelClear ? new Color(0.82f, 0.72f, 1f) : new Color(1f, 0.42f, 0.51f);

        UIElements.VisualElement overlay = FindByName(root, "goOverlay");
        if (overlay != null)
        {
            overlay.style.flexGrow = 1;
            overlay.style.alignItems = UIElements.Align.Center;
            overlay.style.justifyContent = UIElements.Justify.Center;
            overlay.style.paddingTop = 20;
            overlay.style.paddingBottom = 20;
            overlay.style.paddingLeft = 20;
            overlay.style.paddingRight = 20;
            overlay.style.backgroundColor = new Color(0.02f, 0.027f, 0.07f, 0.94f);
        }

        UIElements.VisualElement card = FindByName(root, "goCard");
        if (card != null)
        {
            card.style.width = 500;
            card.style.maxWidth = UIElements.Length.Percent(94);
            card.style.paddingTop = 26;
            card.style.paddingBottom = 20;
            card.style.paddingLeft = 30;
            card.style.paddingRight = 30;
            card.style.backgroundColor = new Color(0.05f, 0.06f, 0.14f, 1f);
            card.style.borderTopLeftRadius = 24;
            card.style.borderTopRightRadius = 8;
            card.style.borderBottomLeftRadius = 8;
            card.style.borderBottomRightRadius = 24;
            card.style.borderLeftWidth = 5;
            card.style.borderLeftColor = accent;
            card.style.borderTopWidth = 1;
            card.style.borderTopColor = new Color(1f, 1f, 1f, 0.16f);
            card.style.borderRightWidth = 1;
            card.style.borderRightColor = new Color(1f, 1f, 1f, 0.08f);
            card.style.borderBottomWidth = 3;
            card.style.borderBottomColor = new Color(0f, 0f, 0f, 0.7f);
            card.style.alignItems = UIElements.Align.Center;
            card.style.overflow = UIElements.Overflow.Hidden;
        }

        UIElements.VisualElement accentEl = FindByName(root, "goAccent");
        if (accentEl != null)
        {
            accentEl.style.position = UIElements.Position.Absolute;
            accentEl.style.left = 0;
            accentEl.style.right = 0;
            accentEl.style.top = 0;
            accentEl.style.bottom = 0;
            accentEl.style.borderLeftWidth = 2;
            accentEl.style.borderRightWidth = 2;
            accentEl.style.borderTopWidth = 2;
            accentEl.style.borderBottomWidth = 2;
            accentEl.style.borderTopLeftRadius = 24;
            accentEl.style.borderTopRightRadius = 8;
            accentEl.style.borderBottomLeftRadius = 8;
            accentEl.style.borderBottomRightRadius = 24;
            accentEl.style.borderLeftColor = accent;
            accentEl.style.borderTopColor = new Color(accent.r, accent.g, accent.b, 0.45f);
            accentEl.style.borderRightColor = new Color(accent.r, accent.g, accent.b, 0.45f);
            accentEl.style.borderBottomColor = new Color(0f, 0f, 0f, 0.4f);
        }

        UIElements.VisualElement glow = FindByName(root, "goGlow");
        if (glow != null)
        {
            glow.style.position = UIElements.Position.Absolute;
            glow.style.left = UIElements.Length.Percent(15);
            glow.style.right = UIElements.Length.Percent(15);
            glow.style.top = -40;
            glow.style.height = 180;
            glow.style.backgroundColor = new Color(accent.r, accent.g, accent.b, 0.18f);
            glow.style.borderTopLeftRadius = 90;
            glow.style.borderTopRightRadius = 90;
            glow.style.borderBottomLeftRadius = 90;
            glow.style.borderBottomRightRadius = 90;
        }

        UIElements.VisualElement iconRow = FindByName(root, "goIconRow");
        if (iconRow != null)
        {
            iconRow.style.flexDirection = UIElements.FlexDirection.Row;
            iconRow.style.alignItems = UIElements.Align.Center;
            iconRow.style.justifyContent = UIElements.Justify.Center;
            iconRow.style.marginBottom = 10;
        }

        UIElements.VisualElement iconCircle = FindByName(root, "goIconCircle");
        if (iconCircle != null)
        {
            iconCircle.style.width = 68;
            iconCircle.style.height = 68;
            iconCircle.style.borderTopLeftRadius = 34;
            iconCircle.style.borderTopRightRadius = 34;
            iconCircle.style.borderBottomLeftRadius = 34;
            iconCircle.style.borderBottomRightRadius = 34;
            iconCircle.style.alignItems = UIElements.Align.Center;
            iconCircle.style.justifyContent = UIElements.Justify.Center;
            iconCircle.style.backgroundColor = new Color(accent.r, accent.g, accent.b, 0.15f);
            iconCircle.style.borderLeftWidth = 2;
            iconCircle.style.borderLeftColor = new Color(accent.r, accent.g, accent.b, 0.45f);
            iconCircle.style.borderTopWidth = 2;
            iconCircle.style.borderTopColor = accentBright;
            iconCircle.style.borderRightWidth = 2;
            iconCircle.style.borderRightColor = new Color(0f, 0f, 0f, 0.4f);
            iconCircle.style.borderBottomWidth = 2;
            iconCircle.style.borderBottomColor = new Color(0f, 0f, 0f, 0.55f);
        }

        UIElements.Label iconGlyph = FindByName(root, "goIcon") as UIElements.Label;
        if (iconGlyph != null)
        {
            iconGlyph.style.fontSize = 34;
            iconGlyph.style.color = accent;
            iconGlyph.style.unityTextAlign = TextAnchor.MiddleCenter;
        }

        UIElements.Label title = FindByName(root, "goTitle") as UIElements.Label;
        if (title != null)
        {
            title.style.fontSize = 34;
            title.style.color = Color.white;
            title.style.unityTextAlign = TextAnchor.MiddleCenter;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.marginBottom = 3;
            title.style.whiteSpace = UIElements.WhiteSpace.Normal;
        }

        UIElements.Label subtitle = FindByName(root, "goSubtitle") as UIElements.Label;
        if (subtitle != null)
        {
            subtitle.style.fontSize = 13;
            subtitle.style.color = new Color(1f, 1f, 1f, 0.58f);
            subtitle.style.unityTextAlign = TextAnchor.MiddleCenter;
            subtitle.style.marginBottom = 14;
            subtitle.style.whiteSpace = UIElements.WhiteSpace.Normal;
        }

        UIElements.VisualElement divider = FindByName(root, "goDivider");
        if (divider != null)
        {
            divider.style.flexDirection = UIElements.FlexDirection.Row;
            divider.style.alignItems = UIElements.Align.Center;
            divider.style.justifyContent = UIElements.Justify.Center;
            divider.style.width = UIElements.Length.Percent(100);
            divider.style.marginBottom = 14;
        }
        UIElements.VisualElement divLine1 = FindByName(root, "goDivLine1");
        UIElements.VisualElement divLine2 = FindByName(root, "goDivLine2");
        if (divLine1 != null) { divLine1.style.flexGrow = 1; divLine1.style.height = 1; divLine1.style.backgroundColor = new Color(accent.r, accent.g, accent.b, 0.45f); }
        if (divLine2 != null) { divLine2.style.flexGrow = 1; divLine2.style.height = 1; divLine2.style.backgroundColor = new Color(accent.r, accent.g, accent.b, 0.45f); }

        UIElements.Label divStar = FindByName(root, "goDivStar") as UIElements.Label;
        if (divStar != null)
        {
            divStar.style.color = accent;
            divStar.style.fontSize = 12;
            divStar.style.unityTextAlign = TextAnchor.MiddleCenter;
        }

        // Stats: color de cada badge segun su clase.
        StyleBadge(FindByName(root, "goStatEnemiesBadge"), new Color(1f, 0.18f, 0.33f));
        StyleBadge(FindByName(root, "goStatBombsBadge"), new Color(1f, 0.57f, 0f));
        StyleBadge(FindByName(root, "goStatTimeBadge"), new Color(0.25f, 0.77f, 1f));
        StyleBadge(FindByName(root, "goStatLevelBadge"), new Color(0.70f, 0.53f, 1f));

        UIElements.VisualElement stats = FindByName(root, "goStats");
        if (stats != null)
        {
            stats.style.flexDirection = UIElements.FlexDirection.Row;
            stats.style.alignItems = UIElements.Align.Stretch;
            stats.style.justifyContent = UIElements.Justify.Center;
            stats.style.width = UIElements.Length.Percent(100);
            stats.style.marginBottom = 14;
        }
        StyleStatCell(FindByName(root, "goStatEnemies"), accent);
        StyleStatCell(FindByName(root, "goStatBombs"), accent);
        StyleStatCell(FindByName(root, "goStatTime"), accent);
        StyleStatCell(FindByName(root, "goStatLevel"), accent);
        StyleStatText(FindByName(root, "goStatEnemiesLabel"), 9);
        StyleStatText(FindByName(root, "goStatBombsLabel"), 9);
        StyleStatText(FindByName(root, "goStatTimeLabel"), 9);
        StyleStatText(FindByName(root, "goStatLevelLabel"), 9);
        StyleStatValue(FindByName(root, "goStatEnemiesValue"));
        StyleStatValue(FindByName(root, "goStatBombsValue"));
        StyleStatValue(FindByName(root, "goStatTimeValue"));
        StyleStatValue(FindByName(root, "goStatLevelValue"));

        // Franja de record Endless (solo visible en Endless).
        UIElements.VisualElement record = FindByName(root, "goRecord");
        if (record != null)
        {
            record.style.flexDirection = UIElements.FlexDirection.Row;
            record.style.alignItems = UIElements.Align.Center;
            record.style.justifyContent = UIElements.Justify.Center;
            record.style.width = UIElements.Length.Percent(100);
            record.style.marginBottom = 14;
            record.style.paddingTop = 8;
            record.style.paddingBottom = 8;
            record.style.paddingLeft = 14;
            record.style.paddingRight = 14;
            record.style.backgroundColor = new Color(0.09f, 0.05f, 0.17f, 0.92f);
            record.style.borderLeftWidth = 4;
            record.style.borderLeftColor = accent;
            record.style.borderTopWidth = 1;
            record.style.borderTopColor = new Color(accent.r, accent.g, accent.b, 0.45f);
            record.style.borderRightWidth = 1;
            record.style.borderRightColor = new Color(1f, 1f, 1f, 0.07f);
            record.style.borderBottomWidth = 2;
            record.style.borderBottomColor = new Color(0f, 0f, 0f, 0.5f);
        }
        UIElements.Label recordKicker = FindByName(root, "goRecordKicker") as UIElements.Label;
        if (recordKicker != null) { recordKicker.style.fontSize = 8; recordKicker.style.color = accent; recordKicker.style.unityFontStyleAndWeight = FontStyle.Bold; recordKicker.style.letterSpacing = 2; }
        UIElements.Label recordText = FindByName(root, "goRecordText") as UIElements.Label;
        if (recordText != null) { recordText.style.fontSize = 12; recordText.style.color = new Color(0.95f, 0.93f, 1f, 1f); recordText.style.unityFontStyleAndWeight = FontStyle.Bold; recordText.style.whiteSpace = UIElements.WhiteSpace.Normal; }
        UIElements.Label recordTrophy = FindByName(root, "goRecordTrophy") as UIElements.Label;
        if (recordTrophy != null) { recordTrophy.style.fontSize = 18; recordTrophy.style.color = new Color(1f, 0.84f, 0.31f, 1f); recordTrophy.style.marginRight = 8; }
        UIElements.Label recordInf = FindByName(root, "goRecordInf") as UIElements.Label;
        if (recordInf != null) { recordInf.style.fontSize = 16; recordInf.style.color = accent; recordInf.style.marginLeft = 8; }

        // Fila de botones (flex row: los dos botones lado a lado).
        UIElements.VisualElement btnRow = FindByName(root, "goBtnRow");
        if (btnRow != null)
        {
            btnRow.style.width = UIElements.Length.Percent(100);
            btnRow.style.flexDirection = UIElements.FlexDirection.Row;
            btnRow.style.alignItems = UIElements.Align.Center;
            btnRow.style.justifyContent = UIElements.Justify.Center;
            btnRow.style.marginBottom = 12;
        }

        // Botones.
        UIElements.Button primary = FindByName(root, "btnPrimary") as UIElements.Button;
        StyleButton(primary, accent, accentBright);
        UIElements.Button menu = FindByName(root, "btnMenu") as UIElements.Button;
        StyleButton(menu, new Color(1f, 1f, 1f, 0.08f), new Color(1f, 1f, 1f, 0.18f));

        UIElements.Label primaryLabel = FindByName(root, "btnPrimaryLabel") as UIElements.Label;
        if (primaryLabel != null)
        {
            primaryLabel.style.fontSize = 15;
            primaryLabel.style.color = new Color(1f, 1f, 1f, 0.95f);
            primaryLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            primaryLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            primaryLabel.style.whiteSpace = UIElements.WhiteSpace.Normal;
        }
        UIElements.Label menuLabel = FindByName(root, "btnMenuLabel") as UIElements.Label;
        if (menuLabel != null)
        {
            menuLabel.style.fontSize = 14;
            menuLabel.style.color = new Color(1f, 1f, 1f, 0.82f);
            menuLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            menuLabel.style.whiteSpace = UIElements.WhiteSpace.Normal;
        }
        UIElements.Label primaryIcon = FindByName(root, "btnPrimaryIcon") as UIElements.Label;
        if (primaryIcon != null) primaryIcon.style.fontSize = 16;
        UIElements.Label menuIcon = FindByName(root, "btnMenuIcon") as UIElements.Label;
        if (menuIcon != null) menuIcon.style.fontSize = 16;

        UIElements.Label footer = FindByName(root, "goFooter") as UIElements.Label;
        if (footer != null)
        {
            footer.style.fontSize = 10;
            footer.style.color = new Color(1f, 1f, 1f, 0.38f);
            footer.style.unityTextAlign = TextAnchor.MiddleCenter;
            footer.style.whiteSpace = UIElements.WhiteSpace.Normal;
        }
    }

    private static void StyleBadge(UIElements.VisualElement badge, Color tint)
    {
        if (badge == null) return;
        badge.style.width = 28;
        badge.style.height = 28;
        badge.style.borderTopLeftRadius = 8;
        badge.style.borderTopRightRadius = 8;
        badge.style.borderBottomLeftRadius = 8;
        badge.style.borderBottomRightRadius = 8;
        badge.style.alignItems = UIElements.Align.Center;
        badge.style.justifyContent = UIElements.Justify.Center;
        badge.style.marginBottom = 4;
        badge.style.backgroundColor = new Color(tint.r, tint.g, tint.b, 0.28f);
        badge.style.borderTopWidth = 1;
        badge.style.borderLeftWidth = 1;
        badge.style.borderRightWidth = 1;
        badge.style.borderBottomWidth = 1;
        badge.style.borderTopColor = new Color(tint.r, tint.g, tint.b, 0.45f);
        badge.style.borderLeftColor = new Color(tint.r, tint.g, tint.b, 0.40f);
        badge.style.borderRightColor = new Color(tint.r, tint.g, tint.b, 0.40f);
        badge.style.borderBottomColor = new Color(tint.r, tint.g, tint.b, 0.55f);
    }

    private static void StyleStatText(UIElements.VisualElement label, float size)
    {
        if (label == null) return;
        label.style.fontSize = size;
        label.style.color = new Color(1f, 1f, 1f, 0.48f);
        label.style.unityFontStyleAndWeight = FontStyle.Bold;
        label.style.unityTextAlign = TextAnchor.MiddleCenter;
        label.style.marginBottom = 2;
        label.style.whiteSpace = UIElements.WhiteSpace.Normal;
    }

    private static void StyleStatValue(UIElements.VisualElement value)
    {
        if (value == null) return;
        value.style.fontSize = 13;
        value.style.color = Color.white;
        value.style.unityFontStyleAndWeight = FontStyle.Bold;
        value.style.unityTextAlign = TextAnchor.MiddleCenter;
        value.style.whiteSpace = UIElements.WhiteSpace.Normal;
    }

    private static void StyleStatCell(UIElements.VisualElement cell, Color accent)
    {
        if (cell == null) return;
        cell.style.flexGrow = 1;
        cell.style.flexShrink = 1;
        cell.style.flexDirection = UIElements.FlexDirection.Column;
        cell.style.alignItems = UIElements.Align.Center;
        cell.style.justifyContent = UIElements.Justify.Center;
        cell.style.marginLeft = 4;
        cell.style.marginRight = 4;
        cell.style.paddingTop = 10;
        cell.style.paddingBottom = 10;
        cell.style.paddingLeft = 4;
        cell.style.paddingRight = 4;
        cell.style.minHeight = 80;
        cell.style.backgroundColor = new Color(1f, 1f, 1f, 0.04f);
        cell.style.borderLeftWidth = 3;
        cell.style.borderLeftColor = new Color(accent.r, accent.g, accent.b, 0.45f);
        cell.style.borderTopWidth = 1;
        cell.style.borderTopColor = new Color(1f, 1f, 1f, 0.08f);
        cell.style.borderRightWidth = 1;
        cell.style.borderRightColor = new Color(1f, 1f, 1f, 0.05f);
        cell.style.borderBottomWidth = 1;
        cell.style.borderBottomColor = new Color(0f, 0f, 0f, 0.4f);
        cell.style.borderTopLeftRadius = 6;
        cell.style.borderTopRightRadius = 12;
        cell.style.borderBottomLeftRadius = 12;
        cell.style.borderBottomRightRadius = 6;
    }

    private static void StyleButton(UIElements.Button btn, Color bg, Color borderTop)
    {
        if (btn == null) return;
        btn.style.flexGrow = 1;
        btn.style.flexShrink = 1;
        btn.style.marginLeft = 5;
        btn.style.marginRight = 5;
        btn.style.height = 48;
        btn.style.minHeight = 48;
        btn.style.flexDirection = UIElements.FlexDirection.Row;
        btn.style.alignItems = UIElements.Align.Center;
        btn.style.justifyContent = UIElements.Justify.Center;
        btn.style.paddingLeft = 12;
        btn.style.paddingRight = 12;
        btn.style.backgroundColor = bg;
        btn.style.borderTopLeftRadius = 6;
        btn.style.borderTopRightRadius = 14;
        btn.style.borderBottomLeftRadius = 14;
        btn.style.borderBottomRightRadius = 6;
        btn.style.borderTopWidth = 1;
        btn.style.borderTopColor = borderTop;
        btn.style.borderLeftWidth = 1;
        btn.style.borderLeftColor = new Color(1f, 1f, 1f, 0.22f);
        btn.style.borderRightWidth = 1;
        btn.style.borderRightColor = new Color(0f, 0f, 0f, 0.35f);
        btn.style.borderBottomWidth = 3;
        btn.style.borderBottomColor = new Color(0f, 0f, 0f, 0.6f);
    }

    private IEnumerator AnimateGameOverAccent(UIElements.VisualElement accent, bool isLevelClear)
    {
        if (accent == null) yield break;
        float t = 0f;
        while (accent != null && accent.panel != null)
        {
            t += Time.unscaledDeltaTime * 2.5f;
            float p = (Mathf.Sin(t) + 1f) * 0.5f;
            accent.style.opacity = 0.55f + 0.45f * p;
            yield return null;
        }
    }

}