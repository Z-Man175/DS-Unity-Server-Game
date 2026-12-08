using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class HUD : MonoBehaviour
{
    public GameObject hudPanel;
    public Image myBar, enemyBar;
    public TMP_Text myHp, enemyHp, weaponText, waitingText, resultText, returnText;

    float resultShownAt = -1f;

    void Update()
    {
        var me = Player.Local;
        hudPanel.SetActive(me != null);          // only visible while you're in a match
        if (me == null) { resultShownAt = -1f; return; }

        // Find the opponent (the other spawned player, if any)
        Player enemy = null;
        foreach (var p in Player.All) if (p != me) enemy = p;

        // My stats
        myBar.fillAmount = me.health.Value / (float)Player.MaxHealth;
        myHp.text = "HP " + me.health.Value;
        weaponText.text = "Weapon: " + me.WeaponName;

        // Opponent stats, or the waiting message
        enemyBar.gameObject.SetActive(enemy != null);
        enemyHp.gameObject.SetActive(enemy != null);
        waitingText.gameObject.SetActive(enemy == null);
        if (enemy != null)
        {
            enemyBar.fillAmount = enemy.health.Value / (float)Player.MaxHealth;
            enemyHp.text = "HP " + enemy.health.Value;
        }
        else waitingText.text = "Waiting for opponent...";

        // Result banner
        var gm = GameManager.Instance;
        bool over = gm != null && gm.IsSpawned && gm.WinnerId != ulong.MaxValue;
        resultText.gameObject.SetActive(over);
        returnText.gameObject.SetActive(over);

        if (over)
        {
            bool won = gm.WinnerId == me.OwnerClientId;

            if (resultShownAt < 0)                // first frame of the result
            {
                resultShownAt = Time.time;
                if (won) Sfx.Win(); else Sfx.Lose();
            }

            resultText.text = won ? "YOU WIN" : "YOU LOSE";
            resultText.color = won ? new Color(0.3f, 0.9f, 0.4f) : new Color(0.95f, 0.3f, 0.3f);

            int left = Mathf.CeilToInt(gm.returnDelay - (Time.time - resultShownAt));
            returnText.text = "Returning to menu in " + Mathf.Max(left, 0) + "...";
        }
        else resultShownAt = -1f;
    }
}