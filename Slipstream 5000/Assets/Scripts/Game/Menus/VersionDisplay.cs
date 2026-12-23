using UnityEngine;

namespace Slipstream.Game
{
    public class VersionDisplay : MonoBehaviour
    {
        public TMPro.TextMeshProUGUI versionLabel;
        // Start is called once before the first execution of Update after the MonoBehaviour is created
        void Start()
        {
            versionLabel.text = "Tim Rachor Games\nv" + Application.version;
        }

    }
}
