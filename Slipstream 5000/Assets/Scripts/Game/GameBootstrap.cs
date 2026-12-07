using UnityEngine;
using UnityEngine.SceneManagement;

namespace Slipstream.Game
{
    /// <summary>
    /// The one object that survives scene loads: the runner (fixed-step clock) and the input
    /// router live on it, so a scene change never resets the time base or the mapping.  It
    /// creates itself if a scene forgot it, which keeps Play Mode working from any scene.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    [DisallowMultipleComponent]
    public sealed class GameBootstrap : MonoBehaviour
    {
        public static GameBootstrap Instance { get; private set; }

        public SimulationRunner Runner { get; private set; }
        public InputRouter Input { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void EnsureExists()
        {
            if (Instance != null) return;
            var go = new GameObject("Slipstream (bootstrap)");
            go.AddComponent<GameBootstrap>();
            DontDestroyOnLoad(go);
        }

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);

            Runner = GetComponent<SimulationRunner>();
            if (Runner == null) Runner = gameObject.AddComponent<SimulationRunner>();

            Input = GetComponent<InputRouter>();
            if (Input == null) Input = gameObject.AddComponent<InputRouter>();
            Input.enabled = true;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Load a scene by name, keeping the runner and the clock.</summary>
        public void GoTo(string sceneName) => SceneManager.LoadScene(sceneName);
    }
}
