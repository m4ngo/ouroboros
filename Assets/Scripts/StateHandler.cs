using System.Collections.Generic;
using System;
using UnityEngine;
using UnityEngine.SceneManagement;

public class StateHandler : MonoBehaviour
{
    [System.Serializable]
    public class BoardState
    {
        public List<Vector2Int> snakePositions;
        public BoardTile[,] boardTiles;
        public int maxSnakeSize;
        public Vector2Int facingDir;
        public bool isGameover;

        public BoardState(List<Vector2Int> snakePositions, BoardTile[,] boardTiles, int maxSnakeSize, Vector2Int facingDir, bool isGameover)
        {
            // Make sure to clone all references! Don't get mutated
            this.snakePositions = new List<Vector2Int>(snakePositions);
            this.boardTiles = CloneBoardTiles(boardTiles);
            this.maxSnakeSize = maxSnakeSize;
            this.facingDir = facingDir;
            this.isGameover = isGameover;
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int h = maxSnakeSize * 31 + facingDir.x * 7 + facingDir.y;
                h = h * 31 + (isGameover ? 1 : 0);
                foreach (var p in snakePositions) h = (h * 31 + p.x) * 31 + p.y;
                foreach (var t in boardTiles)     h = h * 31 + (int)t.type * 2 + (t.isActive ? 1 : 0);
                return h;
            }
        }
    }

    [System.Serializable]
    public class BoardTile
    {
        public enum Type
        {
            WALL = 0,
            APPLE,
            PORTAL,
            BONFIRE,
        }

        public Type type;
        public GameObject tileObject;
        public bool isActive;

        public BoardTile Clone()
        {
            return new BoardTile(this.type, this.tileObject, this.isActive);
        }

        public BoardTile(Type type, GameObject tileObject, bool isActive = true)
        {
            this.type = type;
            this.tileObject = tileObject;
            this.isActive = isActive;
        }

        public void Update()
        {
            if (tileObject != null)
            {
                tileObject.SetActive(isActive);
            }
        }

        public void SetActive(bool isActive)
        {
            this.isActive = isActive;
            tileObject.SetActive(isActive);
        }
    }

    private static BoardTile[,] CloneBoardTiles(BoardTile[,] tiles)
    {
        BoardTile[,] boardTiles = new BoardTile[tiles.GetLength(0), tiles.GetLength(1)];
        for (int x = 0; x < boardTiles.GetLength(0); x++)
        {
            for (int y = 0; y < boardTiles.GetLength(1); y++)
            {
                boardTiles[x, y] = tiles[x, y].Clone();
            }
        }
        return boardTiles;
    }

    [Header("Board State")]
    [SerializeField] private Vector2Int boardSize = new Vector2Int(8, 8);
    [SerializeField] private SpriteRenderer boardSprite;
    [SerializeField] private List<BoardState> boardHistory = new List<BoardState>();
    private List<Vector2Int> lanterns = new List<Vector2Int>();
    // private bool gameover = false;

    [Header("Board Init Detector")]
    [SerializeField] private LayerMask boardTileMask;
    private BoardTile[,] boardTiles;

    [Header("Snake State")]
    [SerializeField] private List<Vector2Int> snakePositions = new List<Vector2Int>();
    [SerializeField] private int maxSnakeSize = 8;
    private SnakeRenderer snake;
    [SerializeField] private Vector2Int facingDir;

    private int randWalkStuckTimer = 0;
    private int randWalk; // > 0 while the exhaustive walker is running
    private HashSet<int> visited = new HashSet<int>();  // hashes of states already expanded
    private List<int> nextDir = new List<int>();         // per boardHistory depth: next direction index (0-3) to try
    private static bool autoExplore = false;             // survives scene loads: start the walker automatically in the next level

    public bool HasSnakePos(Vector2Int pos)
    {
        return snakePositions.Contains(pos);
    }

    private System.Collections.IEnumerator Start()
    {
        // Initialize board
        InitializeBoard();

        // Initialize snake
        snake = GetComponent<SnakeRenderer>();
        if (snakePositions.Count >= 2)
        {
            facingDir = snakePositions[snakePositions.Count - 1] - snakePositions[snakePositions.Count - 2];
        }
        snake.SetPositions(snakePositions, facingDir);
        
        DatasetCollector.Instance.NewLevel();

        DateTime requested = DateTime.UtcNow;
        UpdateBoardState(facingDir);

        if (autoExplore)
        {
            // wait until the start state's screenshot is on disk (or 2s pass) so the walker's
            // first move can't replace the pending capture
            string shot = DatasetCollector.Instance.LastScreenshot;
            float timeout = Time.realtimeSinceStartup + 2f;
            do
            {
                yield return null;
            } while (!(System.IO.File.Exists(shot) && System.IO.File.GetLastWriteTimeUtc(shot) >= requested)
                     && Time.realtimeSinceStartup < timeout);
            if (Time.realtimeSinceStartup >= timeout)
            {
                Debug.LogWarning($"Start screenshot {shot} not written after 2s, starting walker anyway.");
            }
            randWalk = 1;
        }
    }

    private void InitializeBoard()
    {
        boardSprite.size = boardSize;
        boardSprite.transform.GetChild(0).localScale = (Vector2)boardSize;
        boardSprite.transform.GetChild(1).localScale = boardSize + Vector2.one * 0.25f;
        boardSprite.transform.position = new Vector2(boardSize.x * 0.5f - 0.5f, boardSize.y * 0.5f - 0.5f);
        GameObject.FindGameObjectWithTag("CameraParent").transform.position = boardSprite.transform.position;
        boardTiles = new BoardTile[boardSize.x, boardSize.y];

        // Check every tile on the board
        for (int x = 0; x < boardSize.x; x++)
        {
            for (int y = 0; y < boardSize.y; y++)
            {
                Collider2D point = Physics2D.OverlapCircle(new Vector2(x, y), 0.05f, boardTileMask);
                if (point == null)
                {
                    boardTiles[x, y] = new BoardTile(BoardTile.Type.WALL, null, false);
                }
                else
                {
                    // Autodetect the tile's type using GameObject tags
                    foreach (BoardTile.Type type in Enum.GetValues(typeof(BoardTile.Type)))
                    {
                        if (point.CompareTag(type.ToString()))
                        {
                            boardTiles[x, y] = new BoardTile(type, point.gameObject);
                            if (type == BoardTile.Type.BONFIRE)
                            {
                                lanterns.Add(new Vector2Int(x, y));
                            }
                            break;
                        }
                    }
                }
            }
        }
    }

    private void Update()
    {
        GetInput();
    }

    private bool Gameover()
    {
        return boardHistory[boardHistory.Count - 1].isGameover;
    }

    private void GetInput()
    {
        if (Gameover())
        {
            if (randWalk > 0)
            {
                // Step back off the win state and keep exploring the parent's other branches
                Undo();
                GUIManager.Instance.SetPage("game");
            }
            return;
        }

        bool paused = GUIManager.Instance.GetPage("game_settings").pageObject.activeInHierarchy;
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            GUIManager.Instance.SetPage(!paused ? "game_settings" : "game");
        }

        if (paused)
        {
            return;
        }

        // Undo
        if (Input.GetKeyDown(KeyCode.Z))
        {
            Undo();
        }

        if (Input.GetKeyDown(KeyCode.R))
        {
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
            SoundManager.Instance.Play(4, 0.15f, true);
            SoundManager.Instance.Play(6, 0.15f, true);
            SoundManager.Instance.Play(0, 0.15f, true);
            SoundManager.Instance.Play(2, 0.15f, true);
        }

        // Snake Movement
        Vector2Int dir = Vector2Int.zero;
        dir.x = Input.GetKeyDown(KeyCode.RightArrow) ? 1 : Input.GetKeyDown(KeyCode.LeftArrow) ? -1 : 0;
        dir.y = Input.GetKeyDown(KeyCode.UpArrow) ? 1 : Input.GetKeyDown(KeyCode.DownArrow) ? -1 : 0;

        // exhaustive walker: depth-first search over every reachable state, using boardHistory as the stack
        if (Input.GetKeyDown(KeyCode.Space))
        {
            while (boardHistory.Count > 1)
            {
                Undo();
            }
            visited.Clear();
            nextDir.Clear();
            randWalk = 1;
            autoExplore = true;
            Application.targetFrameRate = 10000;
        }

        if (randWalk > 0)
        {
            int depth = boardHistory.Count - 1;
            // drop entries for states that were undone
            if (nextDir.Count > boardHistory.Count)
            {
                nextDir.RemoveRange(boardHistory.Count, nextDir.Count - boardHistory.Count);
            }
            // first time at this depth: register the state, prune if it was already explored
            if (nextDir.Count < boardHistory.Count)
            {
                nextDir.Add(visited.Add(boardHistory[depth].GetHashCode()) ? 0 : 4);
            }
            // all 4 directions tried: backtrack (or finish at the root)
            if (nextDir[depth] >= 4)
            {
                if (depth == 0)
                {
                    randWalk = 0;
                    print($"Exhaustive search complete: {visited.Count} states visited.");
                    DatasetCollector.Instance.Flush();
                    autoExplore = GameManager.Instance.HasNextLevel();
                    if (autoExplore)
                    {
                        GameManager.Instance.NextLevel();
                    }
                }
                else
                {
                    Undo();
                }
                return;
            }
            int d = nextDir[depth]++;
            dir = new Vector2Int(d == 0 ? 1 : d == 1 ? -1 : 0,
                                 d == 2 ? 1 : d == 3 ? -1 : 0);
        }

        // Prevent moving in two directions at once, in case of frame perfect input
        if (dir.sqrMagnitude > 1)
        {
            dir.y *= 0;
        }

        if (dir != Vector2.zero)
        {
            Vector2Int end = Vector2Int.RoundToInt(snakePositions[snakePositions.Count - 1] + dir);
            // Prevent the snake from moving out of bounds or over itself
            if (end.x >= boardSize.x || end.y >= boardSize.y || end.x < 0 || end.y < 0)
            {
                snake.Shake(dir);
                randWalkStuckTimer++;
                return;
            }
            if (snakePositions.Contains(end))
            {
                if (snakePositions.Count >= 2)
                {
                    if (facingDir + snakePositions[snakePositions.Count - 1] == snakePositions[0] && end == snakePositions[0])
                    {
                        CheckWinState();
                    }
                }
                if (!Gameover())
                {
                    snake.Shake(dir);
                }
                randWalkStuckTimer++;
                return;
            }

            if (boardTiles[end.x, end.y].isActive)
            {
                // World interactions
                switch (boardTiles[end.x, end.y].type)
                {
                    case BoardTile.Type.WALL:
                        snake.Shake(dir);
                        randWalkStuckTimer++;
                        return;
                    case BoardTile.Type.BONFIRE:
                        snake.Shake(dir);
                        randWalkStuckTimer++;
                        return;
                    case BoardTile.Type.APPLE:
                        RemoveTile(end);
                        maxSnakeSize++;
                        SoundManager.Instance.Play(12, 0.6f, true);
                        break;
                    case BoardTile.Type.PORTAL:
                        EffectManager.Instance.SpawnEffect(0, end);
                        snakePositions.Add(end);

                        if (snakePositions.Count > maxSnakeSize)
                        {
                            snakePositions.RemoveAt(0);
                        }
                        end = Vector2Int.RoundToInt(boardTiles[end.x, end.y].tileObject.transform.GetChild(0).position);
                        EffectManager.Instance.SpawnEffect(0, end);
                        SoundManager.Instance.Play(11, 0.6f, true);
                        break;
                }
            }

            randWalkStuckTimer = 0;
            facingDir = dir;
            snakePositions.Add(end);

            if (snakePositions.Count > maxSnakeSize)
            {
                snakePositions.RemoveAt(0);
            }

            snake.SetPositions(snakePositions, facingDir);
            MoveSound();
            Camera.main.transform.parent.GetComponent<CameraSway>().Nudge(dir, 0.25f);

            // Board state has changed
            UpdateBoardState(dir);
        }
    }

    private void CheckWinState()
    {
        foreach (Vector2Int lantern in lanterns)
        {
            // Ensure all lanterns are lit
            if (!boardTiles[lantern.x, lantern.y].tileObject.transform.GetChild(0).gameObject.activeInHierarchy)
            {
                return;
            }
        }

        UpdateBoardState(Vector2Int.zero, true);
        if (randWalk > 0)
        {
            GUIManager.Instance.SetPage("level_end");
            return;
        }
        StartCoroutine(Win());
    }

    private System.Collections.IEnumerator Win()
    {
        //Debug.Log("Game complete!");

        SoundManager.Instance.Play(0, 0.3f, true);
        yield return new WaitForSecondsRealtime(0.05f);
        SoundManager.Instance.Play(2, 0.3f, true);
        yield return new WaitForSecondsRealtime(0.05f);
        SoundManager.Instance.Play(4, 0.3f, true);
        yield return new WaitForSecondsRealtime(0.05f);
        SoundManager.Instance.Play(7, 0.3f, true);

        snakePositions.Add(snakePositions[0]);
        snake.SetPositions(snakePositions, facingDir);
        snake.Bite(snakePositions[0]);

        yield return new WaitForSecondsRealtime(1f);

        GameManager.Instance.CompleteLevel();
    }

    private void RemoveTile(Vector2Int pos)
    {
        boardTiles[pos.x, pos.y].SetActive(false);
    }

    private void UpdateBoardState(Vector2Int dir, bool win = false)
    {
        CheckLanterns();
        GameManager.Instance.SetSnakeMeter(maxSnakeSize, snakePositions.Count);
        BoardState b = new BoardState(snakePositions, boardTiles, maxSnakeSize, dir, win);
        BoardState prior = boardHistory.Count > 0 ? boardHistory[boardHistory.Count - 1] : null;

        DatasetCollector.Instance.Collect(prior, b);
        boardHistory.Add(b);
    }

    private void Undo()
    {
        if (boardHistory.Count <= 1)
        {
            return;
        }
        boardHistory.RemoveAt(boardHistory.Count - 1);
        MoveSound();
        SetBoardState(boardHistory[boardHistory.Count - 1]);
    }

    private void MoveSound()
    {
        if ((boardHistory.Count - 1) % 7 == 0 && boardHistory.Count > 2)
        {
            SoundManager.Instance.Play(7, 0.2f, true);
            SoundManager.Instance.Play(0, 0.2f, true);
        }
        else
        {
            SoundManager.Instance.Play((boardHistory.Count - 1) % 7, 0.3f, true);
        }
    }

    private void LanternSound(bool ignite)
    {
        if (ignite)
        {
            SoundManager.Instance.Play(13, 0.5f, true);
            return;
        }
        SoundManager.Instance.Play(14, 0.4f, true);
    }

    private void CheckLanterns()
    {
        foreach (Vector2Int lantern in lanterns)
        {
            bool active =
                HasSnakePos(lantern + Vector2Int.up) &&
                HasSnakePos(lantern + Vector2Int.down) &&
                HasSnakePos(lantern + Vector2Int.left) &&
                HasSnakePos(lantern + Vector2Int.right);
            GameObject orb = boardTiles[lantern.x, lantern.y].tileObject.transform.GetChild(0).gameObject;
            if (active && !orb.activeInHierarchy)
            {
                EffectManager.Instance.SpawnEffect(1, lantern);
                LanternSound(true);
            }
            else if (!active && orb.activeInHierarchy)
            {
                EffectManager.Instance.SpawnEffect(2, lantern);
                LanternSound(false);
            }
            orb.SetActive(active);
        }
    }

    private void SetBoardState(BoardState state)
    {
        snakePositions = new List<Vector2Int>(state.snakePositions);
        snake.SetPositions(snakePositions, state.facingDir);
        maxSnakeSize = state.maxSnakeSize;
        facingDir = state.facingDir;

        GameManager.Instance.SetSnakeMeter(maxSnakeSize, snakePositions.Count);

        boardTiles = CloneBoardTiles(state.boardTiles);
        for (int x = 0; x < boardTiles.GetLength(0); x++)
        {
            for (int y = 0; y < boardTiles.GetLength(1); y++)
            {
                boardTiles[x, y].Update();
            }
        }

        CheckLanterns();
    }
}
