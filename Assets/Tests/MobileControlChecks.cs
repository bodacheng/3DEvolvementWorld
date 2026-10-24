#if UNITY_EDITOR
using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

public static class MobileControlChecks
{
    public static void ValidateRuntime()
    {
        var fixture = new GameObject("Mobile input synthetic checks", typeof(RectTransform), typeof(Canvas));
        GameObject temporaryEvents = null;
        Touchscreen testDevice = null;
        try
        {
            fixture.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            EventSystem events = EventSystem.current;
            if (events == null)
            {
                temporaryEvents = new GameObject("Mobile checks event system", typeof(EventSystem));
                events = temporaryEvents.GetComponent<EventSystem>();
            }
            DreamMobileControls controls = fixture.AddComponent<DreamMobileControls>();
            controls.joystick = Surface<DreamTouchJoystick>(fixture.transform, "Move", new Vector2(-180, -90));
            controls.joystick.handle = Surface<Image>(controls.joystick.transform, "Thumb", Vector2.zero).rectTransform;
            controls.lookPad = Surface<DreamTouchLookPad>(fixture.transform, "Look", new Vector2(180, -90));
            controls.sprint = Surface<DreamTouchButton>(fixture.transform, "Sprint", new Vector2(-180, 90));
            Image sprintImage = controls.sprint.gameObject.AddComponent<Image>();
            Color authoredColor = new Color(.72f, .25f, .48f, .83f);
            sprintImage.color = authoredColor;
            controls.sprint.targetGraphic = sprintImage;
            controls.ascend = Surface<DreamTouchButton>(fixture.transform, "Ascend", new Vector2(180, 90));
            controls.Configure(true, true);
            Canvas.ForceUpdateCanvases();

            Vector2 moveCentre = Centre(controls.joystick.transform);
            Vector2 lookCentre = Centre(controls.lookPad.transform);
            PointerEventData move = Pointer(events, 101, moveCentre + new Vector2(200, 0));
            PointerEventData look = Pointer(events, 202, lookCentre);
            PointerEventData sprint = Pointer(events, 303, Centre(controls.sprint.transform));
            PointerEventData ascend = Pointer(events, 404, Centre(controls.ascend.transform));
            controls.joystick.OnPointerDown(move);
            controls.lookPad.OnPointerDown(look);
            controls.sprint.OnPointerDown(sprint);
            controls.ascend.OnPointerDown(ascend);
            Require(controls.MoveInput.x > .99f && Mathf.Abs(controls.MoveInput.y) < .001f &&
                controls.MoveInput.magnitude <= 1.001f && controls.IsSprinting && controls.IsAscending,
                "four independent pointers cannot move, look, sprint and ascend together");
            Require(sprintImage.color == authoredColor && sprintImage.canvasRenderer.GetColor() == controls.sprint.pressedTint,
                "holding a touch button overwrote its authored Image color instead of tinting it");
            Require(Vector2.Distance(controls.joystick.handle.anchoredPosition, new Vector2(64, 0)) < .01f,
                "joystick visual did not follow its clamped input");
            PointerEventData foreign = Pointer(events, 999, moveCentre + new Vector2(-200, 0));
            controls.joystick.OnPointerDown(foreign);
            controls.joystick.OnDrag(foreign);
            controls.joystick.OnPointerUp(foreign);
            controls.sprint.OnPointerUp(foreign);
            controls.lookPad.OnDrag(foreign);
            Require(controls.MoveInput.x > .99f && controls.IsSprinting && controls.ConsumeLookDelta() == Vector2.zero,
                "a different finger stole or released an owned control");

            look.position += new Vector2(40, -20);
            controls.lookPad.OnDrag(look);
            Require(Vector2.Distance(controls.ConsumeLookDelta(), new Vector2(8.8f, -4.4f)) < .01f &&
                controls.ConsumeLookDelta() == Vector2.zero, "look drag was lost or applied repeatedly while stationary");
            controls.lookPad.OnPointerUp(look);
            Require(controls.MoveInput.x > .99f && controls.IsSprinting && !controls.lookPad.IsPressed,
                "releasing look also released movement or sprint");
            controls.joystick.OnPointerUp(move);
            Require(controls.MoveInput == Vector2.zero && controls.joystick.handle.anchoredPosition == Vector2.zero,
                "joystick did not spring to zero on release outside its surface");

            // The UI input module delivers the up event before its drag phase on
            // the release frame, so the up position must finish the last segment.
            look.position = lookCentre;
            controls.lookPad.OnPointerDown(look);
            look.position += new Vector2(20, 10);
            controls.lookPad.OnDrag(look);
            look.position += new Vector2(30, -20);
            controls.lookPad.OnPointerUp(look);
            Require(Vector2.Distance(controls.ConsumeLookDelta(), new Vector2(11f, -2.2f)) < .01f &&
                controls.ConsumeLookDelta() == Vector2.zero, "quick look flick lost its unconsumed or release-frame motion");

            controls.Configure(true, false);
            Require(!controls.IsAscending && !controls.ascend.gameObject.activeSelf,
                "first-person controls exposed the outdoor flight action");
            controls.Configure(true, true);
            Require(!controls.IsAscending, "restoring the ascent button revived an old hold");
            Require(sprintImage.color == authoredColor && sprintImage.canvasRenderer.GetColor() == Color.white,
                "button release or reactivation replaced its authored Image color");

            controls.joystick.OnPointerDown(move);
            controls.sprint.OnPointerDown(sprint);
            controls.lookPad.OnPointerDown(look);
            look.position += Vector2.one * 10f;
            controls.lookPad.OnDrag(look);
            controls.Configure(false, true);
            controls.Configure(true, true);
            controls.joystick.OnDrag(move);
            controls.lookPad.OnDrag(look);
            Require(controls.MoveInput == Vector2.zero && !controls.IsSprinting &&
                controls.ConsumeLookDelta() == Vector2.zero, "hidden controls retained input or re-acquired a cancelled drag");

            controls.joystick.OnPointerDown(move);
            controls.sprint.OnPointerDown(sprint);
            controls.ascend.OnPointerDown(ascend);
            controls.SendMessage("OnApplicationFocus", false, SendMessageOptions.RequireReceiver);
            Require(controls.MoveInput == Vector2.zero && !controls.IsSprinting && !controls.IsAscending,
                "application focus loss retained held mobile actions");
            controls.joystick.OnPointerDown(move);
            controls.sprint.OnPointerDown(sprint);
            controls.SendMessage("OnApplicationPause", true, SendMessageOptions.RequireReceiver);
            Require(controls.MoveInput == Vector2.zero && !controls.IsSprinting,
                "application suspension retained mobile movement");
            controls.joystick.OnPointerDown(move);
            controls.joystick.OnCancel(new BaseEventData(events));
            Require(controls.MoveInput == Vector2.zero, "cancel event retained movement");
            controls.sprint.OnPointerDown(sprint);
            controls.sprint.enabled = false;
            controls.sprint.enabled = true;
            Require(!controls.IsSprinting, "disabling an individual button retained its held state");
            move.position = moveCentre + Vector2.one;
            controls.joystick.OnPointerDown(move);
            Require(controls.MoveInput == Vector2.zero, "joystick dead zone did not suppress centre drift");
            controls.ResetInput();

            testDevice = InputSystem.AddDevice<Touchscreen>();
            var lostMove = ExtendedPointer(events, testDevice, 505, moveCentre + new Vector2(200, 0), controls.joystick.gameObject);
            var lostSprint = ExtendedPointer(events, testDevice, 606, sprint.position, controls.sprint.gameObject);
            var lostLook = ExtendedPointer(events, testDevice, 707, lookCentre, controls.lookPad.gameObject);
            controls.joystick.OnPointerDown(lostMove);
            controls.sprint.OnPointerDown(lostSprint);
            controls.lookPad.OnPointerDown(lostLook);
            lostLook.position += Vector2.one * 20f;
            controls.lookPad.OnDrag(lostLook);
            Require(controls.MoveInput.x > .99f && controls.IsSprinting, "valid InputSystem event ownership was rejected");
            // Processing right/middle button state overwrites pointerPress on
            // the shared event even while the physical touch remains held.
            lostMove.pointerPress = null;
            lostSprint.pointerPress = null;
            lostLook.pointerPress = null;
            Require(controls.MoveInput.x > .99f && controls.IsSprinting && controls.lookPad.IsPressed,
                "shared event button state cancelled a still-owned touch");
            // ResetPointers clears device when retiring pointers without an up.
            lostMove.device = null;
            lostSprint.device = null;
            lostLook.device = null;
            Require(controls.MoveInput == Vector2.zero && !controls.IsSprinting && controls.ConsumeLookDelta() == Vector2.zero,
                "retired InputSystem pointers left ghost movement, held buttons or look deltas");
            move.position = moveCentre + new Vector2(200, 0);
            controls.joystick.OnPointerDown(move);
            controls.sprint.OnPointerDown(sprint);
            InputSystem.ResetDevice(testDevice, true);
            Require(controls.MoveInput == Vector2.zero && !controls.IsSprinting,
                "input device reset left mobile actions held");
            controls.joystick.OnPointerDown(move);
            controls.sprint.OnPointerDown(sprint);
            InputSystem.RemoveDevice(testDevice);
            testDevice = null;
            Require(controls.MoveInput == Vector2.zero && !controls.IsSprinting && sprintImage.color == authoredColor,
                "input device removal left movement held or changed the authored button style");
            Debug.Log("MOBILE_CONTROLS_PASS: four-pointer ownership, bounded joystick, full look flicks, authored button colors, held actions, ascent gating and release/cancel/focus/pause/module/device reset");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(fixture);
            if (testDevice != null && testDevice.added) InputSystem.RemoveDevice(testDevice);
            if (temporaryEvents != null) UnityEngine.Object.DestroyImmediate(temporaryEvents);
        }
    }

    private static T Surface<T>(Transform parent, string name, Vector2 position) where T : Component
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rect = go.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.sizeDelta = new Vector2(160, 160);
        rect.anchoredPosition = position;
        return go.AddComponent<T>();
    }

    private static Vector2 Centre(Transform target)
    {
        var rect = (RectTransform)target;
        return RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
    }

    private static PointerEventData Pointer(EventSystem events, int id, Vector2 position) =>
        new PointerEventData(events) { pointerId = id, position = position, button = PointerEventData.InputButton.Left };

    private static ExtendedPointerEventData ExtendedPointer(EventSystem events, InputDevice device, int id, Vector2 position, GameObject owner) =>
        new ExtendedPointerEventData(events) { pointerId = id, position = position, button = PointerEventData.InputButton.Left,
            device = device, pointerType = UIPointerType.Touch, touchId = id, pointerPress = owner };

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Mobile controls: " + message);
    }
}
#endif
