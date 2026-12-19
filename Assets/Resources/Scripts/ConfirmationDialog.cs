using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Yes or no question of the old interface. The prefabs refer to it; the app itself asks through ModalDialogView.</summary>
/// <remarks>
/// Hides itself before anything below it wakes up, and then costs nothing. The execution order is what makes that work: an object
/// that is hidden by somebody else first would run Awake only when it is shown, and hide again.
/// </remarks>
[DefaultExecutionOrder(-1100)]
public class ConfirmationDialog : MonoBehaviour
{
    [Header("UI")]
    [SerializeField] private TextMeshProUGUI messageText;
    [SerializeField] private Button yesButton;
    [SerializeField] private Button noButton;

    private Action<bool> _onResult;

    private void Awake()
    {
        yesButton.onClick.AddListener(() => Resolve(true));
        noButton.onClick.AddListener(() => Resolve(false));
        gameObject.SetActive(false);
    }

    public void Show(string message, Action<bool> onResult)
    {
        messageText.text = message;
        _onResult = onResult;
        gameObject.SetActive(true);
    }

    private void Resolve(bool result)
    {
        // Cleared first: the answer may lead to the next question.
        Action<bool> onResult = _onResult;
        _onResult = null;
        gameObject.SetActive(false);
        onResult?.Invoke(result);
    }
}
