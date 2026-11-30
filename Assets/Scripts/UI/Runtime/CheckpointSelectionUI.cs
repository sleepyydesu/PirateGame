using System;
using System.Collections.Generic;
using PirateGame.UI;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class CheckpointSelectionUI : MonoBehaviour
{
    [Header("Panel")]
    [SerializeField] GameObject panel;

    [Header("List")]
    [SerializeField] ScrollRect scrollRect;
    [SerializeField] Transform contentRoot;
    [SerializeField] Button checkpointButtonPrefab;
    [SerializeField] TMP_Text emptyMessage;

    [Header("Controls")]
    [SerializeField] Button closeButton;

    const float RepeatDelay = 0.35f;
    const float RepeatRate = 0.11f;

    readonly List<Button> checkpointButtons = new();
    readonly Vector3[] viewportCorners = new Vector3[4];
    readonly Vector3[] rowCorners = new Vector3[4];

    Action<string> onCheckpointSelected;
    Action onClosed;

    int selectedIndex;
    int heldDirection;
    int openedFrame = -1;
    float nextRepeat;

    public bool IsOpen => panel != null && panel.activeSelf;

    void Awake()
    {
        if (panel != null)
            panel.SetActive(false);

        if (closeButton != null)
            closeButton.onClick.AddListener(Close);
    }

    public void Open(Action<string> selectedCallback, Action closedCallback)
    {
        if (panel == null || contentRoot == null || checkpointButtonPrefab == null)
        {
            Debug.LogError("[CheckpointSelectionUI] Panel, Content Root or Button Prefab is missing.", this);
            return;
        }

        onCheckpointSelected = selectedCallback;
        onClosed = closedCallback;

        panel.SetActive(true);
        openedFrame = Time.frameCount;

        BuildCheckpointList();

        selectedIndex = 0;
        heldDirection = 0;

        LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)contentRoot);

        if (scrollRect != null)
            scrollRect.verticalNormalizedPosition = 1f;

        if (checkpointButtons.Count > 0)
            SelectRow(0);
    }

    void BuildCheckpointList()
    {
        ClearList();

        SaveData data = SaveSystem.Data;

        if (data.litTorches == null || data.litTorches.Count == 0)
        {
            ShowEmptyMessage("No unlocked checkpoints yet.");
            return;
        }

        if (emptyMessage != null)
            emptyMessage.gameObject.SetActive(false);

        foreach (string checkpointId in data.litTorches)
        {
            if (string.IsNullOrEmpty(checkpointId))
                continue;

            CreateCheckpointButton(checkpointId);
        }

        if (checkpointButtons.Count == 0)
        {
            ShowEmptyMessage("No available checkpoints found.");
        }
    }

    static string RowName(Button button)
    {
        CheckpointRowView row = button.GetComponent<CheckpointRowView>();
        return row != null ? row.Name : button.name;
    }

    void CreateCheckpointButton(string checkpointId)
    {
        Button button = Instantiate(checkpointButtonPrefab, contentRoot);

        TMP_Text label = button.GetComponentInChildren<TMP_Text>();

        if (label != null)
            label.text = checkpointId;

        button.onClick.AddListener(() => SelectCheckpoint(checkpointId));

        checkpointButtons.Add(button);
    }

    void ShowEmptyMessage(string message)
    {
        if (emptyMessage == null)
            return;

        emptyMessage.text = message;
        emptyMessage.gameObject.SetActive(true);
    }

    void ClearList()
    {
        checkpointButtons.Clear();

        for (int i = contentRoot.childCount - 1; i >= 0; i--)
        {
            GameObject child = contentRoot.GetChild(i).gameObject;
            child.SetActive(false);
            Destroy(child);
        }
    }

    void SelectRow(int index)
    {
        selectedIndex = index;

        Button button = checkpointButtons[index];
        button.Select();
        EnsureVisible(button);
    }

    void EnsureVisible(Button button)
    {
        if (scrollRect == null || scrollRect.viewport == null)
            return;

        LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)contentRoot);

        scrollRect.viewport.GetWorldCorners(viewportCorners);
        ((RectTransform)button.transform).GetWorldCorners(rowCorners);

        float scale = contentRoot.lossyScale.y;
        float over = rowCorners[1].y - viewportCorners[1].y;
        float under = viewportCorners[0].y - rowCorners[0].y;

        RectTransform content = scrollRect.content;

        if (over > 0f)
            content.anchoredPosition -= new Vector2(0f, over / scale);
        else if (under > 0f)
            content.anchoredPosition += new Vector2(0f, under / scale);
    }

    void Update()
    {
        if (!IsOpen || Time.frameCount == openedFrame)
            return;

        Keyboard kb = Keyboard.current;
        Gamepad pad = Gamepad.current;

        bool back =
            (kb != null && kb.escapeKey.wasPressedThisFrame) ||
            (pad != null && pad.buttonEast.wasPressedThisFrame);

        if (back)
        {
            Close();
            return;
        }

        if (checkpointButtons.Count == 0)
            return;

        bool submit =
            (kb != null &&
             (kb.eKey.wasPressedThisFrame ||
              kb.enterKey.wasPressedThisFrame ||
              kb.numpadEnterKey.wasPressedThisFrame ||
              kb.spaceKey.wasPressedThisFrame)) ||
            (pad != null && pad.buttonSouth.wasPressedThisFrame);

        int direction = ReadVerticalDirection(kb, pad);

        if (direction != 0)
        {
            int next = (selectedIndex + direction + checkpointButtons.Count)
                       % checkpointButtons.Count;
            SelectRow(next);
        }

        if (submit && selectedIndex >= 0 &&
            selectedIndex < checkpointButtons.Count)
        {
            checkpointButtons[selectedIndex].onClick.Invoke();
        }
    }

    int ReadVerticalDirection(Keyboard kb, Gamepad pad)
    {
        int raw = 0;

        if ((kb != null &&
             (kb.wKey.isPressed || kb.upArrowKey.isPressed)) ||
            (pad != null &&
             (pad.dpad.up.isPressed || pad.leftStick.y.ReadValue() > 0.5f)))
        {
            raw = -1;
        }
        else if ((kb != null &&
                  (kb.sKey.isPressed || kb.downArrowKey.isPressed)) ||
                 (pad != null &&
                  (pad.dpad.down.isPressed || pad.leftStick.y.ReadValue() < -0.5f)))
        {
            raw = 1;
        }

        if (raw == 0)
        {
            heldDirection = 0;
            return 0;
        }

        float now = Time.unscaledTime;

        if (raw != heldDirection)
        {
            heldDirection = raw;
            nextRepeat = now + RepeatDelay;
            return raw;
        }

        if (now >= nextRepeat)
        {
            nextRepeat = now + RepeatRate;
            return raw;
        }

        return 0;
    }

    void SelectCheckpoint(string checkpointId)
    {
        onCheckpointSelected?.Invoke(checkpointId);
    }

    public void Close()
    {
        if (!IsOpen)
            return;

        panel.SetActive(false);
        onClosed?.Invoke();
    }

    void OnDisable()
    {
        heldDirection = 0;
    }
}