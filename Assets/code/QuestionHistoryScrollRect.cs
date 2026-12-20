using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

// 只在 Windows 的做題紀錄列表使用，保留 ScrollRect 原本的拖曳與邊界處理。
public sealed class QuestionHistoryScrollRect : ScrollRect
{
    public float wheelStep;

    public override void OnScroll(PointerEventData data)
    {
        // Unity 2022 的 Windows 滾輪一格為 120，再由 UI 模組乘上 scrollDeltaPerTick。
        float tick = data.currentInputModule is InputSystemUIInputModule module
            ? 120f * Mathf.Abs(module.scrollDeltaPerTick) : 1f;
        float delta = Mathf.Max(Mathf.Abs(data.scrollDelta.x), Mathf.Abs(data.scrollDelta.y));
        if (delta == 0f) return;

        // 小幅觸控板捲動保留比例，單次過大的輸入最多移動一個步距。
        StopMovement();
        scrollSensitivity = wheelStep / Mathf.Max(tick, delta);
        base.OnScroll(data);
    }
}
