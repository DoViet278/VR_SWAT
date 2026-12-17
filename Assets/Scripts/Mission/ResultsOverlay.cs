using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace VRSwat.Mission
{
    // The last camera in the XR stack draws the menus and controller lines with fresh depth in both eyes.
    public static class ResultsOverlay
    {
        public static void Show(Camera eye, ResultsAnchor anchor)
        {
            int layer = LayerMask.NameToLayer("Mission Results");
            int mask = 1 << layer;
            var go = new GameObject("Results Camera");
            go.transform.SetParent(eye.transform, false);
            var overlay = go.AddComponent<Camera>();
            overlay.CopyFrom(eye);
            overlay.cullingMask = mask;
            overlay.useOcclusionCulling = false;
            var data = overlay.GetUniversalAdditionalCameraData();
            data.renderType = CameraRenderType.Overlay;
            data.allowXRRendering = true;
            data.renderShadows = false;
            eye.GetUniversalAdditionalCameraData().cameraStack.Add(overlay);
            eye.cullingMask &= ~mask;

            foreach (Transform child in anchor.GetComponentsInChildren<Transform>(true))
                child.gameObject.layer = layer;
            // World Space canvas: worldCamera chỉ là camera xử lý sự kiện, việc vẽ đi theo layer (overlay vẫn vẽ).
            // CurvedUI đổi điểm tia chạm sang toạ độ màn hình bằng camera này, nên phải là camera mắt
            // (giống CurvedUIXRPointer gán), dùng overlay thì tia trỏ trúng mà bấm không ăn.
            foreach (var canvas in anchor.GetComponentsInChildren<Canvas>(true))
                canvas.worldCamera = eye;
            foreach (var raycaster in anchor.GetComponentsInChildren<TrackedDeviceGraphicRaycaster>(true))
            {
                raycaster.checkFor2DOcclusion = false;
                raycaster.checkFor3DOcclusion = false;
                raycaster.blockingMask = 0;
            }

            var player = SwatPlayerHealth.Instance;
            if (player) player.Invulnerable = true;
            foreach (var move in Object.FindObjectsByType<LocomotionProvider>(FindObjectsSortMode.None))
                move.enabled = false;

            foreach (var interactor in eye.transform.root.GetComponentsInChildren<XRBaseInteractor>(true))
            {
                if (interactor is XRSocketInteractor) continue;
                if (interactor.hasSelection && interactor.interactionManager)
                    interactor.interactionManager.CancelInteractorSelection((IXRSelectInteractor)interactor);
                interactor.interactionLayers = 0;
                if (interactor is NearFarInteractor nearFar)
                {
                    nearFar.enableNearCasting = false;
                    nearFar.enableFarCasting = true;
                    nearFar.enableUIInteraction = true;
                    if (nearFar.farInteractionCaster is CurveInteractionCaster caster)
                        caster.raycastMask = mask;
                }
                else if (interactor is XRRayInteractor ray)
                {
                    ray.raycastMask = mask;
                    ray.enableUIInteraction = true;
                }
            }
            foreach (var line in eye.transform.root.GetComponentsInChildren<LineRenderer>(true))
            {
                line.gameObject.layer = layer;
                line.sortingOrder = GameOverMenu.SortingOrder + 1;
            }
        }
    }
}
