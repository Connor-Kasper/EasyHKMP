// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using Hkmp.Ui.Component;
using Hkmp.Util;
using InControl;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Hkmp.Ui;

/// <summary>
/// Makes a panel usable with a controller and with the arrow keys. The panel is next to a menu of the game, which has
/// buttons of its own: the player can go from one to the other.
/// </summary>
internal class PanelFocus {
    /// <summary>
    /// Components with less vertical distance than this are in the same row.
    /// </summary>
    private const float RowDistance = 5f;

    /// <summary>
    /// The components of the panel.
    /// </summary>
    private readonly ComponentGroup _group;

    /// <summary>
    /// Whether the panel is above the menu of the game, otherwise it is on the right of it.
    /// </summary>
    private readonly bool _isAboveMenu;

    /// <summary>
    /// Function to get the button in the menu of the game to go to from the panel if none was chosen there before.
    /// </summary>
    private readonly Func<Selectable> _getMenuButton;

    /// <summary>
    /// What the button for going back does, or null to go to the menu of the game.
    /// </summary>
    private readonly Action _goBack;

    private readonly MenuInput _input = new();

    /// <summary>
    /// The components that can be chosen right now.
    /// </summary>
    private readonly List<IFocusable> _items = [];

    /// <summary>
    /// The chosen component, or null if the player is in the menu of the game.
    /// </summary>
    private IFocusable _focused;

    /// <summary>
    /// The component to choose as soon as the menu is ready, or null.
    /// </summary>
    private IFocusable _next;

    /// <summary>
    /// Whether the component to choose next is there because of a click.
    /// </summary>
    private bool _isNextClicked;

    /// <summary>
    /// Whether the player pressed a button on the chosen component right now.
    /// </summary>
    private bool _isSubmitting;

    /// <summary>
    /// Whether to go to the menu of the game in the next frame.
    /// </summary>
    private bool _isLeaving;

    /// <summary>
    /// The button that was last chosen in the menu of the game, or null.
    /// </summary>
    private GameObject _menuButton;

    /// <summary>
    /// The part of the game's menus that chooses what is under the mouse, while that is turned off, or null.
    /// </summary>
    private HollowKnightInputModule _mouseModule;

    private bool _wasActive;
    private bool _wasTyping;
    private Vector3 _mousePosition;

    /// <param name="group">The components of the panel.</param>
    /// <param name="isAboveMenu">Whether the panel is above the menu of the game, otherwise it is on the right.</param>
    /// <param name="getMenuButton">Function to get the button in the menu of the game to go to from the panel if none was
    /// chosen there before.</param>
    /// <param name="goBack">What the button for going back does, or null to go to the menu of the game.</param>
    public PanelFocus(ComponentGroup group, bool isAboveMenu, Func<Selectable> getMenuButton, Action goBack = null) {
        _group = group;
        _isAboveMenu = isAboveMenu;
        _getMenuButton = getMenuButton;
        _goBack = goBack;

        MonoBehaviourUtil.Instance.OnUpdateEvent += OnUpdate;
    }

    /// <summary>
    /// Choose a component as soon as the menu is ready.
    /// </summary>
    public void FocusNext(IFocusable item) {
        _next = item;
        _isNextClicked = !_isSubmitting;
    }

    private void OnUpdate() {
        var eventSystem = EventSystem.current;

        if (!_group.IsActive()) {
            if (_wasActive) {
                _wasActive = false;
                _isLeaving = false;

                // The menus of the game only choose their first button if nothing else is chosen
                if (_focused != null && eventSystem != null && eventSystem.currentSelectedGameObject == _focused.FocusObject) {
                    eventSystem.SetSelectedGameObject(null);
                }

                SetFocused(null);
                SetMouseChooses(eventSystem, true);
            }

            return;
        }

        // The game turns this off while it goes from one menu to another
        if (eventSystem == null || !eventSystem.sendNavigationEvents) {
            return;
        }

        if (!_wasActive) {
            _wasActive = true;
            _wasTyping = false;
            _menuButton = null;
            _mousePosition = Input.mousePosition;
            _input.Start();
        }

        // Also while typing, so that keys that are still held afterwards don't count
        _input.IsTextChosen = _focused is InputComponent;
        _input.Update();

        if (_isLeaving) {
            _isLeaving = false;
            FocusMenu(eventSystem);
            return;
        }

        _items.Clear();
        _group.GetFocusable(_items);

        if (_next != null) {
            var next = _next;
            _next = null;

            // The press that led here is over then, otherwise it would count for this one too
            if (_items.Contains(next)) {
                Focus(eventSystem, next);

                // After a click, the keyboard is probably the next thing the player uses. An address stays hidden though
                if (_isNextClicked && next is InputComponent and not HiddenInputComponent) {
                    SetMouseChooses(eventSystem, false);
                    next.Submit();
                }

                return;
            }
        }

        var selected = eventSystem.currentSelectedGameObject;
        if (_focused != null && !_items.Contains(_focused)) {
            // It is gone, such as a friend who stopped hosting
            var nearest = GetNearest(_focused.GetPosition());
            if (nearest != null) {
                Focus(eventSystem, nearest);
            } else {
                FocusMenu(eventSystem);
            }

            return;
        }

        if (_focused != null && selected == null) {
            // The mouse left it, or there was a click next to the buttons
            eventSystem.SetSelectedGameObject(_focused.FocusObject);
        } else if (_focused != null && selected != _focused.FocusObject) {
            // Something else was clicked
            SetFocused(_items.Find(item => item.FocusObject == selected));
        } else if (_focused == null && selected != null) {
            SetFocused(_items.Find(item => item.FocusObject == selected));
        }

        if (_focused == null && selected != null) {
            _menuButton = selected;
        }

        var isTyping = _focused is { IsTyping: true };
        var wasTyping = _wasTyping;
        _wasTyping = isTyping;
        SetMouseChooses(eventSystem, !isTyping);

        // The keyboard is for writing then, but going somewhere else with the controller still works
        if ((isTyping || wasTyping) && !_input.IsController) {
            return;
        }

        if (!isTyping && Input.mousePosition != _mousePosition) {
            var hovered = _items.Find(item => item.IsHovered);
            if (hovered != null && hovered != _focused) {
                Focus(eventSystem, hovered);
            }
        }

        _mousePosition = Input.mousePosition;

        if (_focused == null) {
            if (_isAboveMenu ? _input.Up : _input.Right) {
                Enter(eventSystem);
            } else if (selected == null && (_input.Up || _input.Down || _input.Left || _input.Right)) {
                // Nothing is chosen after a click next to the buttons
                FocusMenu(eventSystem);
            }

            return;
        }

        if (_input.Up) {
            Move(eventSystem, Vector2.up);
        } else if (_input.Down) {
            Move(eventSystem, Vector2.down);
        } else if (_input.Left) {
            Move(eventSystem, Vector2.left);
        } else if (_input.Right) {
            Move(eventSystem, Vector2.right);
        } else if (_input.Submit) {
            // While typing this only comes from a controller, and shows the keyboard of Steam again
            UIManager.instance.uiAudioPlayer.PlaySubmit();
            _isSubmitting = true;
            SetMouseChooses(eventSystem, _focused is not InputComponent);
            try {
                _focused.Submit();
            } finally {
                _isSubmitting = false;
            }
        } else if (_input.Cancel) {
            if (isTyping) {
                // Only stop typing
                eventSystem.SetSelectedGameObject(null);
                eventSystem.SetSelectedGameObject(_focused.FocusObject);
            } else if (_goBack != null) {
                UIManager.instance.uiAudioPlayer.PlayCancel();
                _goBack.Invoke();
            } else {
                // Not now, because the game could still count this press for the button that is chosen there
                _isLeaving = true;
            }
        }
    }

    /// <summary>
    /// Go from the menu of the game to the panel.
    /// </summary>
    private void Enter(EventSystem eventSystem) {
        IFocusable first = null;
        foreach (var item in _items) {
            var position = item.GetPosition();
            if (first == null) {
                first = item;
                continue;
            }

            // The one that is the nearest to the menu
            var distance = position.y - first.GetPosition().y;
            if (System.Math.Abs(distance) < RowDistance
                    ? position.x < first.GetPosition().x
                    : _isAboveMenu == distance < 0f) {
                first = item;
            }
        }

        if (first != null) {
            UIManager.instance.uiAudioPlayer.PlaySelect();
            Focus(eventSystem, first);
        }
    }

    /// <summary>
    /// Go to the next component in a direction, or to the menu of the game if there is none on that side.
    /// </summary>
    private void Move(EventSystem eventSystem, Vector2 direction) {
        var from = _focused.GetPosition();
        IFocusable best = null;
        var bestRow = 0f;
        var bestSide = 0f;

        foreach (var item in _items) {
            var offset = item.GetPosition() - from;
            var isVertical = direction.y != 0f;
            if (isVertical ? offset.y * direction.y < RowDistance
                    : offset.x * direction.x <= 0f || System.Math.Abs(offset.y) >= RowDistance) {
                continue;
            }

            // The nearest row first, and in that row the one that is the nearest
            var row = isVertical ? System.Math.Abs(offset.y) : 0f;
            var side = System.Math.Abs(offset.x);
            if (best == null || row < bestRow - RowDistance || row < bestRow + RowDistance && side < bestSide) {
                best = item;
                bestRow = row;
                bestSide = side;
            }
        }

        if (best != null) {
            UIManager.instance.uiAudioPlayer.PlaySelect();
            Focus(eventSystem, best);
        } else if (direction == (_isAboveMenu ? Vector2.down : Vector2.left)) {
            FocusMenu(eventSystem);
        }
    }

    private IFocusable GetNearest(Vector2 position) {
        IFocusable nearest = null;
        foreach (var item in _items) {
            if (nearest == null || Vector2.Distance(item.GetPosition(), position) <
                Vector2.Distance(nearest.GetPosition(), position)) {
                nearest = item;
            }
        }

        return nearest;
    }

    private void Focus(EventSystem eventSystem, IFocusable item) {
        SetFocused(item);
        eventSystem.SetSelectedGameObject(item.FocusObject);
    }

    private void FocusMenu(EventSystem eventSystem) {
        SetFocused(null);

        if (_menuButton == null || !_menuButton.activeInHierarchy) {
            var button = _getMenuButton.Invoke();
            _menuButton = button == null ? null : button.gameObject;
        }

        eventSystem.SetSelectedGameObject(_menuButton);
    }

    /// <summary>
    /// Set whether the menus of the game choose what is under the mouse. If the mouse leaves a text field, they choose
    /// nothing, and that would end the typing.
    /// </summary>
    private void SetMouseChooses(EventSystem eventSystem, bool chooses) {
        if (chooses == (_mouseModule == null)) {
            return;
        }

        if (chooses) {
            _mouseModule.focusOnMouseHover = true;
            _mouseModule = null;
        } else if (eventSystem.currentInputModule is HollowKnightInputModule { focusOnMouseHover: true } module) {
            module.focusOnMouseHover = false;
            _mouseModule = module;
        }
    }

    private void SetFocused(IFocusable item) {
        if (item == _focused) {
            return;
        }

        _focused?.SetFocused(false);
        _focused = item;
        _focused?.SetFocused(true);
    }
}
