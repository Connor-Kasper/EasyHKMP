// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Linq;
using Hkmp.Game.Client;
using Hkmp.Util;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Hkmp.Ui;

/// <summary>
/// Entry of the pause menu that brings the player back to their last bench if they are stuck.
/// </summary>
internal class StuckButton {
    // The game ends each entry with a new line, which puts it at the right height
    private const string ButtonText = "I'm Stuck\n";
    private const string ConfirmText = "Go to your last bench?\n";

    /// <summary>
    /// How long the menu takes to open at most, in seconds.
    /// </summary>
    private const float OpenTime = 1.5f;

    /// <summary>
    /// Whether to show the entry.
    /// </summary>
    private readonly Func<bool> _shouldShow;

    private PauseMenuButton _button;
    private Text _text;

    /// <summary>
    /// The entries of the game from top to bottom.
    /// </summary>
    private PauseMenuButton[] _others;

    /// <summary>
    /// What is below our entry, which moves down for it: the last entry and the ornament.
    /// </summary>
    private RectTransform[] _below;

    private float _distance;
    private bool _isShown;
    private bool _isAsking;

    public StuckButton(Func<bool> shouldShow) {
        _shouldShow = shouldShow;

        On.UIManager.UIGoToPauseMenu += (orig, self) => {
            Update(self);
            orig(self);

            if (_isShown) {
                MonoBehaviourUtil.Instance.StartCoroutine(KeepNavigation());
            }
        };
        On.UnityEngine.UI.PauseMenuButton.OnSubmit += OnSubmit;
    }

    private void OnSubmit(
        On.UnityEngine.UI.PauseMenuButton.orig_OnSubmit orig,
        PauseMenuButton self,
        BaseEventData eventData
    ) {
        if (!_button || self != _button) {
            orig(self, eventData);
            return;
        }

        // One press by mistake must not take the player out of a boss fight
        if (!_isAsking) {
            _isAsking = true;
            _text.text = ConfirmText;
            return;
        }

        _isAsking = false;
        _text.text = ButtonText;

        var problem = BenchReturn.Start();
        if (problem != null) {
            UiManager.InternalChatBox.AddMessage(problem);
        }
    }

    /// <summary>
    /// Show or hide the entry before the pause menu opens.
    /// </summary>
    private void Update(UIManager uiManager) {
        var shouldShow = _shouldShow();
        if (!_button) {
            if (!shouldShow || !Create(uiManager)) {
                return;
            }
        }

        _isAsking = false;
        _text.text = ButtonText;

        if (shouldShow == _isShown) {
            return;
        }

        _isShown = shouldShow;
        _button.gameObject.SetActive(shouldShow);
        foreach (var part in _below) {
            part.anchoredPosition += new Vector2(0f, shouldShow ? -_distance : _distance);
        }

        SetNavigation();
    }

    /// <summary>
    /// The game puts its own entries in order while the menu opens and leaves ours out, so set the order again until it is
    /// done.
    /// </summary>
    private IEnumerator KeepNavigation() {
        var end = Time.unscaledTime + OpenTime;
        while (_button && _isShown && Time.unscaledTime < end) {
            SetNavigation();
            yield return null;
        }
    }

    /// <summary>
    /// Set the order of the entries for the keyboard and controllers.
    /// </summary>
    private void SetNavigation() {
        var buttons = _isShown
            ? _others.Take(_others.Length - 1).Append(_button).Append(_others.Last()).ToArray()
            : _others;
        for (var i = 0; i < buttons.Length; i++) {
            buttons[i].navigation = new Navigation {
                mode = Navigation.Mode.Explicit,
                selectOnUp = buttons[(i + buttons.Length - 1) % buttons.Length],
                selectOnDown = buttons[(i + 1) % buttons.Length]
            };
        }
    }

    private bool Create(UIManager uiManager) {
        _isShown = false;
        _others = uiManager.pauseMenuScreen.GetComponentsInChildren<PauseMenuButton>(true)
            .OrderByDescending(button => button.transform.localPosition.y)
            .ToArray();
        if (_others.Length < 2) {
            return false;
        }

        var last = _others[_others.Length - 1];
        var lastRect = (RectTransform) last.transform;
        _distance = ((RectTransform) _others[_others.Length - 2].transform).anchoredPosition.y - lastRect.anchoredPosition.y;

        var gameObject = Object.Instantiate(last.gameObject, last.transform.parent);
        gameObject.name = "StuckButton";
        _button = gameObject.GetComponent<PauseMenuButton>();
        _text = gameObject.GetComponentInChildren<Text>(true);
        foreach (var localize in gameObject.GetComponentsInChildren<AutoLocalizeTextUI>(true)) {
            // It would put the text of the game back
            Object.DestroyImmediate(localize);
        }

        var ornament = uiManager.pauseMenuScreen.transform.Find("BottomFleur") as RectTransform;
        _below = ornament ? [lastRect, ornament] : [lastRect];
        gameObject.SetActive(false);
        return true;
    }
}
