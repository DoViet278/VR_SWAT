using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Haptics;

namespace VRSwat.Restraints
{
    /// <summary>
    /// Còng tay cầm trên tay người chơi: cầm (grab) còng, lại sát người cần còng, chĩa còng về
    /// phía người đó rồi bóp cò -> gọi hàm còng.
    ///
    /// Còng được cả con tin (<see cref="HostageCuffable"/>) và nghi phạm đã / sắp đầu hàng
    /// (<see cref="NPCCuffable"/>): cùng một cặp còng, cùng một nhịp bóp cò, chỉ khác chỗ hạ cánh
    /// (<c>HostageCuffable.CuffNow</c> hay <c>NPCCuffable.CuffNow</c>).
    ///
    /// Cò đọc qua <c>activated</c> của XRI, giống <c>Gun.cs</c> và <c>Detonator</c>, nên tay nào
    /// đang cầm thì cò tay đó tính. Chỉ cần <c>activated</c> chứ không cần <c>deactivated</c>:
    /// bóp cò là một nhịp, không có trạng thái "đang giữ" nào phải dọn khi thả tay.
    ///
    /// Khác với <c>HostageCuffable</c> (còng bằng bàn tay trần, giữ nút Grip mấy giây): ở đây điều
    /// kiện là khoảng cách + hướng chĩa của chính cái còng, nên người chơi phải thực sự đưa còng
    /// về phía con tin chứ không chỉ đứng gần.
    ///
    /// Hàm còng thật chưa viết: <see cref="ApplyCuff"/> là chỗ để nối vào. Ngoài ra mỗi lần bóp cò
    /// hợp lệ đều bắn <see cref="Cuffed"/> và event trong Inspector để script khác nghe được.
    /// </summary>
    [AddComponentMenu("VR SWAT/Handcuff Tool")]
    [DisallowMultipleComponent]
    public class HandcuffTool : MonoBehaviour
    {
        [Serializable]
        public class CuffEvent : UnityEvent<HostageCuffable> { }

        [Serializable]
        public class EnemyCuffEvent : UnityEvent<NPCCuffable> { }

        /// <summary>
        /// Một mục tiêu còng được: con tin hoặc nghi phạm. Hai hệ NPC không có lớp cha chung nên
        /// gói lại ở đây, để phần tìm mục tiêu / chờ anim / tiêu cặp còng chỉ viết một lần.
        /// </summary>
        private readonly struct CuffTargetRef
        {
            public readonly HostageCuffable Hostage;
            public readonly NPCCuffable Enemy;

            public CuffTargetRef(HostageCuffable hostage)
            {
                Hostage = hostage;
                Enemy = null;
            }

            public CuffTargetRef(NPCCuffable enemy)
            {
                Hostage = null;
                Enemy = enemy;
            }

            public bool Exists => Hostage != null || Enemy != null;

            public string Name =>
                Hostage != null ? Hostage.name : Enemy != null ? Enemy.name : "(trống)";
        }

        [Header("Hướng chĩa")]
        [Tooltip("Mũi còng: gốc tia ngắm, trục +Z (forward) là hướng chĩa. Để trống thì lấy " +
                 "transform của chính object này.")]
        [SerializeField] private Transform aimOrigin;

        [Header("Điều kiện còng")]
        [Tooltip("Mũi còng phải cách điểm còng của con tin trong khoảng này (m).")]
        [SerializeField] private float maxDistance = 0.8f;

        [Tooltip("Góc lệch tối đa giữa hướng chĩa của còng và hướng tới con tin (độ). Lệch hơn " +
                 "góc này coi như chưa chĩa vào ai. Chỉ xét khi bật Require Aim.")]
        [SerializeField, Range(5f, 90f)] private float maxAngle = 45f;

        [Tooltip("Bắt phải chĩa mũi còng đúng vào con tin. TẮT (mặc định): chỉ cần đủ gần, ai gần " +
                 "mũi còng nhất thì còng người đó. Bật lên khi hai con tin hay quỳ sát nhau và bạn " +
                 "đã chỉnh Aim Origin đúng hướng — Aim lệch trục mà bật cái này thì bóp cò không " +
                 "bao giờ ăn.")]
        [SerializeField] private bool requireAim;

        [Tooltip("Con tin / nghi phạm chưa đầu hàng thì ép nó đầu hàng rồi còng luôn. Tắt thì " +
                 "phải hô hàng (phím F / nút hô) cho nó quỳ giơ tay trước, chưa quỳ mà bóp cò là trượt.")]
        [SerializeField] private bool forceSurrender = true;

        [Tooltip("Ép đầu hàng thì chờ bấy nhiêu giây rồi mới khoá còng, cho kịp thấy nhịp quỳ " +
                 "xuống giơ tay.")]
        [SerializeField] private float surrenderDelay = 0.4f;

        [Header("Khi còng xong")]
        [Tooltip("Model còng gắn vào cổ tay người bị còng. Để trống thì dùng Cuffs Prefab đã đặt " +
                 "trên HostageCuffable / NPCCuffable của chính người đó.")]
        [SerializeField] private GameObject cuffsPrefab;

        [Tooltip("Còng xong thì cặp còng này rời khỏi tay người chơi: một cặp còng dùng một lần, " +
                 "muốn còng tiếp thì lấy cặp khác. Tắt thì cầm nguyên cặp này còng được người sau.")]
        [SerializeField] private bool consumeOnUse = true;

        [Tooltip("Chờ con tin chạy hết chuỗi anim bị còng rồi mới xoá cặp còng khỏi tay người " +
                 "chơi. Tắt thì cặp còng biến ngay lúc bóp cò, trong khi con tin còn đang quỳ " +
                 "xuống — nhìn như lỗi hơn là như một động tác.")]
        [SerializeField] private bool consumeAfterCuffAnim = true;

        [Tooltip("Chờ bao lâu rồi mới xoá cặp còng đã dùng (giây). Cặp còng biến khỏi tay ngay, " +
                 "nhưng object còn sống thêm chừng này để tiếng còng khoá kịp phát hết.")]
        [SerializeField] private float destroyDelay = 1.5f;

        [Header("Phản hồi")]
        [Tooltip("Tiếng còng khoá lại khi còng thành công.")]
        [SerializeField] private AudioSource cuffSfx;

        [Tooltip("Tiếng lạch cạch khi bóp cò mà chưa chĩa vào con tin nào còng được. Thiếu phản " +
                 "hồi này thì người chơi không biết là mình chĩa lệch hay cái còng hỏng.")]
        [SerializeField] private AudioSource emptyClick;

        [SerializeField, Range(0f, 1f)] private float hapticAmplitude = 0.6f;
        [SerializeField] private float hapticDuration = 0.15f;

        [Tooltip("In log chẩn đoán ra Console: lúc script chạy, lúc cầm/thả, lúc bóp cò, và lý do " +
                 "bóp cò mà không còng được (chưa đầu hàng / quá xa / chĩa lệch). Tắt khi build thật.")]
        [SerializeField] private bool logMissReason = true;

        [Header("Sự kiện")]
        [Tooltip("Gọi khi bóp cò lúc đang chĩa đúng vào một con tin còng được.")]
        [SerializeField] private CuffEvent onCuffed;

        [Tooltip("Gọi khi bóp cò lúc đang chĩa đúng vào một nghi phạm còng được.")]
        [SerializeField] private EnemyCuffEvent onCuffedEnemy;

        /// <summary>Bắn ra khi bóp cò hợp lệ vào con tin, kèm con tin bị còng.</summary>
        public event Action<HandcuffTool, HostageCuffable> Cuffed;

        /// <summary>Bắn ra khi bóp cò hợp lệ vào nghi phạm, kèm nghi phạm bị còng.</summary>
        public event Action<HandcuffTool, NPCCuffable> CuffedEnemy;

        private XRBaseInteractable interactable;

        /// <summary>Đã còng được ai đó và đang chờ anim chạy xong để biến mất.</summary>
        private bool spent;

        /// <summary>Người mà cặp còng này đang chờ anim, để còn gỡ listener.</summary>
        private CuffTargetRef waitingOn;

        /// <summary>Đang có tay người chơi cầm.</summary>
        public bool Held => interactable != null && interactable.isSelected;

        /// <summary>Mũi còng (gốc tia ngắm).</summary>
        public Transform AimOrigin => aimOrigin != null ? aimOrigin : transform;

        /// <summary>
        /// Con tin đang bị chĩa vào và còng được ngay lúc này, hoặc null (nghi phạm thì xem
        /// <see cref="CurrentEnemyTarget"/>). Đọc mỗi frame được, để UI/highlight biết lúc nào
        /// hiện gợi ý "bóp cò để còng".
        /// </summary>
        public HostageCuffable CurrentTarget => Held && !spent ? FindTarget().Hostage : null;

        /// <summary>Nghi phạm đang bị chĩa vào và còng được ngay lúc này, hoặc null.</summary>
        public NPCCuffable CurrentEnemyTarget => Held && !spent ? FindTarget().Enemy : null;

        /// <summary>Đang chĩa vào một ai đó còng được (con tin hay nghi phạm).</summary>
        public bool HasTarget => Held && !spent && FindTarget().Exists;

        private void Awake()
        {
            interactable = GetComponent<XRBaseInteractable>();

            if (interactable == null)
                Debug.LogWarning(
                    $"{name}: thiếu XR Grab Interactable nên không cầm được và không đọc được cò. " +
                    "Thêm XR Grab Interactable (hoặc Hand Posed Grab Interactable) vào object này.",
                    this);
        }

        private void OnEnable()
        {
            if (interactable == null)
                return;

            interactable.activated.AddListener(OnTriggerPressed);

            // Log cầm/thả: tách được "cò không tới script" với "chưa cầm được còng".
            if (logMissReason)
            {
                interactable.selectEntered.AddListener(LogSelectEntered);
                interactable.selectExited.AddListener(LogSelectExited);
                Debug.LogWarning($"{name}: HandcuffTool đang chạy (bản có log). " +
                                 $"Interactable = {interactable.GetType().Name}.", this);
            }
        }

        private void OnDisable()
        {
            // Gỡ trước khi return: con tin giữ delegate trỏ vào component sắp bị huỷ, để lại thì
            // lúc nó bắn tín hiệu sẽ ném MissingReferenceException.
            StopWaiting();

            if (interactable == null)
                return;

            interactable.activated.RemoveListener(OnTriggerPressed);
            interactable.selectEntered.RemoveListener(LogSelectEntered);
            interactable.selectExited.RemoveListener(LogSelectExited);
        }

        private void LogSelectEntered(SelectEnterEventArgs args) =>
            Debug.LogWarning($"{name}: ĐÃ CẦM bằng '{args.interactorObject}' " +
                             $"({args.interactorObject.GetType().Name}). Bóp cò thử xem có log tiếp không.", this);

        private void LogSelectExited(SelectExitEventArgs args) =>
            Debug.LogWarning($"{name}: đã thả.", this);

        private void OnTriggerPressed(ActivateEventArgs args)
        {
            if (logMissReason)
                Debug.LogWarning($"{name}: CÒ TỚI SCRIPT từ '{args.interactorObject}'. Held={Held}.", this);

            if (!Held || spent)
                return;

            CuffTargetRef target = FindTarget();

            // Chĩa lệch, hoặc có ai đó còng trước mình trong đúng frame này.
            if (!target.Exists || !ApplyCuff(target))
            {
                if (emptyClick != null)
                    emptyClick.Play();

                SendHaptic(hapticAmplitude * 0.3f, 0.04f);

                if (logMissReason)
                    Debug.LogWarning($"{name}: bóp cò nhưng không còng được. {MissReason()}", this);

                return;
            }

            if (cuffSfx != null)
                cuffSfx.Play();

            SendHaptic(hapticAmplitude, hapticDuration);

            PlayerVoice.Say(target.Hostage != null ? VoiceLine.CivilianSecured : VoiceLine.Arrest);

            if (target.Hostage != null)
            {
                onCuffed?.Invoke(target.Hostage);
                Cuffed?.Invoke(this, target.Hostage);
            }
            else
            {
                onCuffedEnemy?.Invoke(target.Enemy);
                CuffedEnemy?.Invoke(this, target.Enemy);
            }

            // Tháo còng khỏi tay sau cùng: sfx/haptic/event ở trên còn cần object này còn sống.
            if (!consumeOnUse)
                return;

            if (!consumeAfterCuffAnim)
            {
                Consume();
                return;
            }

            // Đã dùng rồi: khoá cò lại ngay, kẻo trong lúc chờ anim người chơi bóp thêm phát nữa
            // và còng được cả người bên cạnh bằng cặp còng sắp biến mất.
            spent = true;
            waitingOn = target;

            if (target.Hostage != null)
                target.Hostage.CuffAnimFinished += OnHostageCuffAnimFinished;
            else
                target.Enemy.CuffAnimFinished += OnEnemyCuffAnimFinished;
        }

        /// <summary>
        /// Còng tay <paramref name="target"/>: khoá người đó lại (anim Cuffed + thoại "Cuffed" +
        /// <c>OnRestrained</c>) và gắn model còng vào cổ tay.
        ///
        /// Phần việc này nằm trong <see cref="HostageCuffable.CuffNow"/> /
        /// <see cref="NPCCuffable.CuffNow"/> chứ không viết lại ở đây: còng bằng tay trần (giữ
        /// Grip) và còng bằng cặp còng cầm tay phải ra cùng một kết quả, hai đường đi khác nhau mà
        /// cùng một chỗ hạ cánh thì mới không lệch nhau về sau.
        ///
        /// Trả false khi người đó không còng được nữa (chưa đầu hàng / vừa bị người khác còng /
        /// vừa chết) - lúc đó coi như bóp cò trượt.
        /// </summary>
        private bool ApplyCuff(CuffTargetRef target)
        {
            if (target.Hostage != null)
                return target.Hostage.CuffNow(cuffsPrefab, forceSurrender, surrenderDelay);

            return target.Enemy != null
                   && target.Enemy.CuffNow(cuffsPrefab, forceSurrender, surrenderDelay);
        }

        /// <summary>
        /// Người bị còng đã chạy xong chuỗi anim bị còng: giờ cặp còng mới rời khỏi tay người chơi.
        /// </summary>
        private void OnHostageCuffAnimFinished(HostageCuffable target) => OnCuffAnimFinished(target.name);

        private void OnEnemyCuffAnimFinished(NPCCuffable target) => OnCuffAnimFinished(target.name);

        private void OnCuffAnimFinished(string targetName)
        {
            StopWaiting();

            if (logMissReason)
                Debug.LogWarning($"{name}: '{targetName}' còng xong, xoá cặp còng khỏi tay.", this);

            Consume();
        }

        private void StopWaiting()
        {
            if (waitingOn.Hostage != null)
                waitingOn.Hostage.CuffAnimFinished -= OnHostageCuffAnimFinished;
            else if (waitingOn.Enemy != null)
                waitingOn.Enemy.CuffAnimFinished -= OnEnemyCuffAnimFinished;

            waitingOn = default;
        }

        /// <summary>
        /// Cặp còng đã dùng: rời khỏi tay người chơi và tắt hẳn (không cầm lại, không đụng, không
        /// thấy), rồi xoá sau <see cref="destroyDelay"/> giây cho tiếng còng khoá phát hết.
        ///
        /// Xoá ngay trong frame này thì mất luôn tiếng; tắt renderer/collider mà không xoá thì
        /// scene đọng rác vô hình mỗi lần còng.
        /// </summary>
        private void Consume()
        {
            if (interactable != null)
            {
                // Hủy lượt cầm trước khi tắt, nếu không tay người chơi còn dính vào một
                // interactable đã disable (cùng cách GrenadePin nhả chốt).
                if (interactable.interactionManager != null)
                    interactable.interactionManager.CancelInteractableSelection(
                        (IXRSelectInteractable)interactable);

                interactable.enabled = false;
            }

            if (TryGetComponent(out Rigidbody body))
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                body.isKinematic = true;
            }

            foreach (Collider collider in GetComponentsInChildren<Collider>())
                collider.enabled = false;

            foreach (Renderer renderer in GetComponentsInChildren<Renderer>())
                renderer.enabled = false;

            Destroy(gameObject, Mathf.Max(0f, destroyDelay));
        }

        /// <summary>
        /// Người nằm trong <see cref="maxDistance"/>, lệch không quá <see cref="maxAngle"/> so với
        /// hướng chĩa, và còng được (đã đầu hàng, chưa bị còng, còn sống, không bị đồng đội AI còng
        /// tranh). Xét cả con tin lẫn nghi phạm trong cùng một vòng: ai gần / đúng hướng hơn thì
        /// còng người đó; bằng điểm thì con tin thắng (quét trước).
        ///
        /// Chọn theo góc chứ không theo khoảng cách (khi bật Require Aim): hai người quỳ cạnh nhau
        /// thì người mà người chơi chĩa thẳng vào mới là người họ muốn còng, dù người bên cạnh có
        /// nhích gần hơn.
        /// </summary>
        private CuffTargetRef FindTarget()
        {
            Transform tip = AimOrigin;
            float bestDot = Mathf.Cos(maxAngle * Mathf.Deg2Rad);
            float bestDistance = float.MaxValue;
            CuffTargetRef best = default;

            foreach (Hostage hostage in Hostage.Active)
            {
                if (hostage == null || !hostage.TryGetComponent(out HostageCuffable cuffable))
                    continue;

                // Chưa đầu hàng vẫn nhận, miễn là còng được sau khi ép đầu hàng.
                if (!cuffable.IsCuffable && !(forceSurrender && cuffable.CanForceSurrender))
                    continue;

                if (cuffable.IsAICuffing)
                    continue;

                Consider(tip,
                         CuffTarget(hostage.transform, cuffable.CuffPoint, hostage.IsSurrendered),
                         new CuffTargetRef(cuffable), ref best, ref bestDistance, ref bestDot);
            }

            // Nghi phạm: cùng điều kiện, cùng cách tính điểm. Cảnh sát (đồng đội) bỏ qua, và
            // teammate vốn không có NPCCuffable nên lọc hai lần cho chắc.
            foreach (NPC npc in NPC.Active)
            {
                if (npc == null || npc.IsPolice || !npc.TryGetComponent(out NPCCuffable cuffable))
                    continue;

                if (!cuffable.IsCuffable && !(forceSurrender && cuffable.CanForceSurrender))
                    continue;

                if (cuffable.IsAICuffing)
                    continue;

                Consider(tip,
                         CuffTarget(npc.transform, cuffable.CuffPoint, npc.IsSurrendered),
                         new CuffTargetRef(cuffable), ref best, ref bestDistance, ref bestDot);
            }

            return best;
        }

        /// <summary>
        /// Xét một ứng viên: quá xa thì bỏ, còn lại thì so với ứng viên tốt nhất hiện có (theo
        /// khoảng cách, hoặc theo góc chĩa khi bật Require Aim).
        /// </summary>
        private void Consider(Transform tip, Vector3 point, CuffTargetRef candidate,
                              ref CuffTargetRef best, ref float bestDistance, ref float bestDot)
        {
            Vector3 to = point - tip.position;
            float distance = to.magnitude;

            if (distance > maxDistance || distance < 0.0001f)
                return;

            if (!requireAim)
            {
                // Không xét hướng: ai gần mũi còng nhất thì còng người đó.
                if (distance >= bestDistance)
                    return;

                bestDistance = distance;
                best = candidate;
                return;
            }

            float dot = Vector3.Dot(tip.forward, to / distance);

            if (dot <= bestDot)
                return;

            bestDot = dot;
            best = candidate;
        }

        /// <summary>
        /// Điểm trên người bị còng mà mũi còng phải tới gần: điểm giữa hai cổ tay khi người đó đã
        /// đưa tay ra, còn chưa đưa tay thì lấy tầm ngực (gốc chân cộng 1 m) chứ không lấy gốc
        /// chân — đứng cạnh một người đang đứng mà đo tới gót chân thì lúc nào cũng quá xa.
        /// </summary>
        private static Vector3 CuffTarget(Transform root, Transform cuffPoint, bool surrendered)
        {
            if (cuffPoint != null && surrendered)
                return cuffPoint.position;

            return root.position + root.up * 1f;
        }

        /// <summary>
        /// Vì sao lần bóp cò này trượt, xét trên người gần mũi còng nhất (con tin hay nghi phạm):
        /// thiếu phản hồi này thì "bóp cò mà không có gì xảy ra" nhìn y hệt nhau dù nguyên nhân
        /// khác hẳn (chưa đầu hàng, đứng xa, hay chĩa lệch hướng).
        /// </summary>
        private string MissReason()
        {
            Transform tip = AimOrigin;
            string nearestName = null;
            string state = null;
            bool missingCuffable = false;
            float bestDistance = float.MaxValue;
            Vector3 toNearest = Vector3.zero;

            foreach (Hostage hostage in Hostage.Active)
            {
                if (hostage == null) continue;

                hostage.TryGetComponent(out HostageCuffable c);
                Vector3 target = CuffTarget(hostage.transform, c != null ? c.CuffPoint : null,
                                            hostage.IsSurrendered);
                Vector3 to = target - tip.position;

                if (to.magnitude >= bestDistance) continue;

                bestDistance = to.magnitude;
                toNearest = to;
                nearestName = hostage.name;
                missingCuffable = c == null;
                state = c == null
                    ? null
                    : StateOf(hostage.IsDead, hostage.IsRestrained, hostage.IsSurrendered,
                              c.IsAICuffing);
            }

            foreach (NPC npc in NPC.Active)
            {
                if (npc == null || npc.IsPolice) continue;

                npc.TryGetComponent(out NPCCuffable c);
                Vector3 target = CuffTarget(npc.transform, c != null ? c.CuffPoint : null,
                                            npc.IsSurrendered);
                Vector3 to = target - tip.position;

                if (to.magnitude >= bestDistance) continue;

                bestDistance = to.magnitude;
                toNearest = to;
                nearestName = npc.name;
                missingCuffable = c == null;
                state = c == null
                    ? null
                    : StateOf(npc.IsDead, npc.IsRestrained, npc.IsSurrendered, c.IsAICuffing);
            }

            if (nearestName == null)
                return "Không có con tin / nghi phạm nào trong scene (Hostage.Active và NPC.Active rỗng).";

            if (missingCuffable)
                return $"'{nearestName}' thiếu component HostageCuffable / NPCCuffable.";

            float angle = bestDistance < 0.0001f
                ? 0f
                : Vector3.Angle(tip.forward, toNearest / bestDistance);

            string aim = requireAim
                ? $", lệch hướng {angle:0} độ (cần <= {maxAngle:0})"
                : " (đang TẮT Require Aim nên không xét hướng chĩa)";

            return $"Gần nhất: '{nearestName}' - {state}. " +
                   $"Khoảng cách {bestDistance:0.00} m (cần <= {maxDistance:0.00}){aim}.";
        }

        private string StateOf(bool dead, bool restrained, bool surrendered, bool aiCuffing) =>
            dead ? "ĐÃ CHẾT"
            : restrained ? "ĐÃ BỊ CÒNG RỒI"
            : aiCuffing ? "đồng đội AI đang còng"
            : !surrendered && !forceSurrender
                ? "CHƯA ĐẦU HÀNG (hô hàng cho nó quỳ giơ tay trước, hoặc bật Force Surrender " +
                  "trên cặp còng)"
            : "còng được";

        private void SendHaptic(float amplitude, float duration)
        {
            if (interactable == null || amplitude <= 0f)
                return;

            var selecting = interactable.interactorsSelecting;

            for (int i = 0; i < selecting.Count; i++)
            {
                HapticImpulsePlayer player =
                    selecting[i].transform.GetComponentInParent<HapticImpulsePlayer>();

                if (player != null)
                    player.SendHapticImpulse(amplitude, duration);
            }
        }

        private void OnDrawGizmosSelected()
        {
            Transform tip = AimOrigin;

            Gizmos.color = Color.cyan;
            Gizmos.DrawRay(tip.position, tip.forward * maxDistance);

            // Tắt Require Aim thì vùng còng là quả cầu quanh mũi còng, không phải cái nón.
            if (!requireAim)
            {
                Gizmos.DrawWireSphere(tip.position, maxDistance);
                return;
            }

            // Vành nón ở đầu tia: cho thấy maxAngle rộng tới đâu.
            float radius = Mathf.Tan(maxAngle * Mathf.Deg2Rad) * maxDistance;
            Vector3 end = tip.position + tip.forward * maxDistance;

            for (int i = 0; i < 16; i++)
            {
                float a = i / 16f * Mathf.PI * 2f;
                float b = (i + 1) / 16f * Mathf.PI * 2f;
                Gizmos.DrawLine(
                    end + (tip.right * Mathf.Cos(a) + tip.up * Mathf.Sin(a)) * radius,
                    end + (tip.right * Mathf.Cos(b) + tip.up * Mathf.Sin(b)) * radius);
            }
        }
    }
}
