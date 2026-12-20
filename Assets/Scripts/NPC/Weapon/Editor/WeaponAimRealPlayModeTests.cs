using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using T = NPCPlayModeTests;

/// <summary>
/// Test Play Mode Weapon.AimReal (Main Scene): nòng súng của Teammate / Enemy chĩa thẳng vào thứ đang canh / đang bắn.
/// Đo lúc render (sau mọi LateUpdate: anim, chỉnh nòng, IK...) góc giữa trục nòng và hướng từ đầu nòng tới điểm cần chĩa:
/// 1. Teammate canh một điểm (TeammateNodeUtils.HoldAim(point), như lệnh Hold / Clear);
/// 2. Teammate canh nghi phạm (HoldAim(GameObject), như canh người đã khống chế) — nghi phạm cử động vẫn bám theo;
/// 3. Enemy giơ súng không có mục tiêu (KeepAiming(): đi cảnh giác) — nòng thẳng theo hướng thân, ngang;
/// 4. Enemy / Teammate bắn theo đúng luồng AI (KeepAiming(target) mỗi frame, chỉ bóp cò khi IsAimSettledOn):
///    phát đầu tiên (súng vừa giơ lên từ tư thế hạ) cũng phải chĩa vào mục tiêu.
/// </summary>
[InitializeOnLoad]
public static class WeaponAimRealPlayModeTests
{
    static WeaponAimRealPlayModeTests() => T.Register("Weapon.AimReal", Run, 200f, false);

    [MenuItem("Tools/VR SWAT/Tests/Weapon - Aim Real (Main Scene)")]
    private static void RunMenu() => T.Run("Weapon.AimReal");

    private const float MaxHoldError = 4f;
    private const float MaxShotError = 4f;

    // ---------- Đo lúc render ----------
    private static System.Func<float> s_measure;
    private static float s_max;
    private static int s_samples;

    private static void OnRender(ScriptableRenderContext ctx, List<Camera> cams)
    {
        if (s_measure == null) return;
        s_max = Mathf.Max(s_max, s_measure());
        s_samples++;
    }

    private static float BarrelError(NPCWeaponHolder holder, Vector3 point)
    {
        Transform m = holder.Weapon.Muzzle;
        return Vector3.Angle(m.forward, point - m.position);
    }

    private static Vector3 ChestOf(GameObject go)
    {
        Animator a = go.GetComponentInChildren<Animator>();
        Transform c = a != null && a.isHuman ? a.GetBoneTransform(HumanBodyBones.Chest) : null;
        return c != null ? c.position : NPCConditionUtils.CenterOf(go);
    }

    /// <summary>Đo trong duration giây, mỗi frame gọi drive (giữ hành vi), trả độ lệch lớn nhất (lúc render; không có frame render thì đo trong Update).</summary>
    private static IEnumerator<float> Measure(float settle, float duration, System.Action drive, System.Func<float> err, float[] result)
    {
        for (float t = 0f; t < settle; t += Time.deltaTime) { drive(); yield return 0f; }
        s_max = 0f;
        s_samples = 0;
        s_measure = err;
        float upd = 0f;
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            drive();
            yield return 0f;
            upd = Mathf.Max(upd, err());
        }
        s_measure = null;
        result[0] = s_samples > 0 ? s_max : upd;
        result[1] = s_samples;
    }

    private static void Freeze(GameObject go)
    {
        if (go.TryGetComponent(out Unity.Behavior.BehaviorGraphAgent g)) g.enabled = false;
        if (go.TryGetComponent(out NavMeshAgent ag) && ag.enabled && ag.isOnNavMesh) ag.ResetPath();
        Animator a = go.GetComponentInChildren<Animator>();
        if (a != null) a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        // Không có mục tiêu thật nên nghe tiếng súng (của chính test) sẽ quay đi; AI giao chiến thật tự tắt việc này.
        if (go.TryGetComponent(out NPCNoiseAttention na)) na.enabled = false;
    }

    /// <summary>Hướng nằm ngang trong khoảng yaw quanh mặt NPC mà đoạn từ ngực tới điểm cách dist không bị chắn.</summary>
    private static bool ClearPointAround(GameObject self, float dist, float h, out Vector3 point)
    {
        Vector3 from = self.transform.position + Vector3.up * h;
        foreach (float yaw in new[] { 25f, -25f, 0f, 50f, -50f, 90f, -90f, 135f, -135f, 180f })
        {
            Vector3 dir = Quaternion.Euler(0f, yaw, 0f) * self.transform.forward;
            dir.y = 0f;
            bool blocked = Physics.SphereCastAll(from, 0.15f, dir.normalized, dist + 0.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                .Any(h => !h.collider.transform.IsChildOf(self.transform) // người khác (NPC đứng gần) cũng chắn
                          && (h.collider.attachedRigidbody == null || h.collider.attachedRigidbody.isKinematic)); // cửa (kinematic) cũng chắn
            if (!blocked)
            {
                point = from + dir.normalized * dist;
                return true;
            }
        }
        point = default;
        return false;
    }

    private static IEnumerator<float> Run()
    {
        RenderPipelineManager.beginContextRendering += OnRender;
        try
        {
            IEnumerator<float> e = Body();
            while (e.MoveNext()) yield return e.Current;
        }
        finally
        {
            RenderPipelineManager.beginContextRendering -= OnRender;
            s_measure = null;
        }
    }

    private static IEnumerator<float> Body()
    {
        T.ShowTeammates();
        yield return 0.5f;
        Teammate mate = Teammate.Active.FirstOrDefault(t => t != null && !t.IsDead);
        NPC enemy = T.FirstSuspect();
        if (!T.Check(mate != null && enemy != null, "scene có Teammate và Enemy")) yield break;
        NavMeshAgent mateAgent = mate.GetComponent<NavMeshAgent>();
        NPCWeaponHolder mateGun = mate.GetComponentInChildren<NPCWeaponHolder>();
        NPCWeaponHolder enemyGun = enemy.GetComponentInChildren<NPCWeaponHolder>();
        if (!T.Check(mateGun != null && mateGun.HasWeapon && enemyGun != null && enemyGun.HasWeapon, "cả hai có súng")) yield break;
        if (NPCMorale.Of(enemy) != null) NPCMorale.Of(enemy).enabled = false;
        // Nghi phạm đứng trước mặt, trong tầm nhìn: đồng đội khác (AI đang chạy) không được bắn hạ; giữ nghi phạm sống suốt test.
        foreach (Teammate other in Teammate.Active.Where(o => o != null && o != mate).ToList()) other.gameObject.SetActive(false);
        enemy.SetMaxHealth(100000f);
        Freeze(mate.gameObject);
        Freeze(enemy.gameObject);
        T.MovePlayerAway(mate.transform.position, 30f);
        // Nghi phạm đứng chỗ trống ~5 m trước Teammate (không khuất sau tường: khuất thì nòng phải hạ / chĩa góc khuất,
        // xem test Weapon.LineOfFire).
        bool placed = false;
        for (float dd = 5f; dd >= 2.5f && !placed; dd -= 0.5f)
        {
            if (!ClearPointAround(mate.gameObject, dd + 0.6f, 1.3f, out Vector3 spot)) continue;
            Vector3 dirTo = spot - (mate.transform.position + Vector3.up * 1.3f);
            dirTo.y = 0f;
            if (!NavMesh.SamplePosition(mate.transform.position + dirTo.normalized * dd, out NavMeshHit eh, 0.4f, NavMesh.AllAreas)) continue;
            if (Mathf.Abs(eh.position.y - mate.transform.position.y) > 0.2f) continue;
            if (enemy.TryGetComponent(out NavMeshAgent ea) && ea.enabled) ea.Warp(eh.position); else enemy.transform.position = eh.position;
            enemy.transform.rotation = Quaternion.LookRotation(-dirTo);
            placed = true;
        }
        T.Check(placed, "đặt nghi phạm chỗ trống trước Teammate");
        yield return 0.5f;
        var r = new float[2];

        // 1. Teammate canh một điểm (lệnh Hold Aim / Clear): điểm lệch 25° so với hướng đang đứng, 5 m, ngang ngực.
        if (T.Check(ClearPointAround(mate.gameObject, 3.5f, 1.3f, out Vector3 point), "Teammate: có điểm canh không bị chắn"))
        {
            IEnumerator<float> m = Measure(1.5f, 1.2f, () => TeammateNodeUtils.HoldAim(mate, mateAgent, point), () => BarrelError(mateGun, point), r);
            while (m.MoveNext()) yield return m.Current;
            T.Check(r[0] <= MaxHoldError, $"Teammate canh điểm: nòng chĩa vào điểm (lệch tối đa {r[0]:0.0}° <= {MaxHoldError}°, {r[1]:0} frame render)");
        }

        // 2. Teammate canh nghi phạm (HoldAim(GameObject)): chĩa vào ngực, nghi phạm cử động (xoay người) vẫn bám.
        {
            Vector3 face0 = enemy.transform.forward;
            string blockedBy = null;
            float t0 = Time.time;
            IEnumerator<float> m = Measure(1.5f, 1.5f, () =>
            {
                TeammateNodeUtils.HoldAim(mate, mateAgent, enemy.gameObject);
                enemy.transform.rotation = Quaternion.LookRotation(Quaternion.Euler(0f, Mathf.Sin((Time.time - t0) * 2f) * 40f, 0f) * face0);
                if (mateGun.IsLineOfFireBlocked) blockedBy = $"{mateGun.LineOfFireBlock} {mateGun.LineOfFireBlocker}";
            }, () => BarrelError(mateGun, ChestOf(enemy.gameObject)), r);
            while (m.MoveNext()) yield return m.Current;
            T.Log($"   Teammate cách nghi phạm {Vector3.Distance(mate.transform.position, enemy.transform.position):0.0} m, đường bắn bị chắn: {blockedBy ?? "không"}");
            T.Check(r[0] <= MaxHoldError, $"Teammate canh nghi phạm: nòng chĩa vào ngực nghi phạm (lệch tối đa {r[0]:0.0}° <= {MaxHoldError}°)");
        }
        mateGun.StopAiming();

        // 3. Enemy giơ súng không có mục tiêu (đi cảnh giác): nòng thẳng theo hướng thân, ngang.
        {
            IEnumerator<float> m = Measure(1f, 1f, () => enemyGun.KeepAiming(), () =>
            {
                Vector3 f = enemyGun.Weapon.Muzzle.forward;
                Vector3 body = enemy.transform.forward;
                body.y = 0f;
                return Vector3.Angle(f, body.normalized);
            }, r);
            while (m.MoveNext()) yield return m.Current;
            T.Check(r[0] <= MaxHoldError, $"Enemy giơ súng không mục tiêu: nòng thẳng hướng thân, ngang (lệch tối đa {r[0]:0.0}° <= {MaxHoldError}°)");
        }
        enemyGun.StopAiming();
        yield return 0.8f;

        // 4. Bắn theo luồng AI: súng đang hạ, KeepAiming(target) mỗi frame, chỉ bóp cò khi IsAimSettledOn. Bia: capsule ngang ngực.
        GameObject bia = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        bia.name = "NPCTest_AimRealTarget";
        bia.transform.localScale = new Vector3(0.45f, 0.9f, 0.45f);
        foreach ((string who, NPCAgentBase self, NPCWeaponHolder gun) in new[] { ("Enemy", (NPCAgentBase)enemy, enemyGun), ("Teammate", mate.GetComponent<NPCAgentBase>(), mateGun) })
        {
            if (!T.Check(ClearPointAround(self.gameObject, 3.5f, 1.3f, out Vector3 at), $"{who}: có chỗ đặt bia không bị chắn")) continue;
            bia.transform.position = at - Vector3.up * 0.4f;
            Physics.SyncTransforms();
            float worst = 0f, firstErr = -1f, waited = 0f, unsettledErr = 0f;
            int shots = 0, onTarget = 0;
            for (int burst = 0; burst < 3; burst++)
            {
                gun.StopAiming();
                yield return 1f; // hạ súng hẳn rồi mới giơ lên bắn (như vừa đi tới chỗ / vừa đứng dậy)
                float start = Time.time;
                int fired = 0;
                float faceAt = -1f;
                while (fired < 3 && Time.time - start < 3f)
                {
                    if (self is NPC) NPCActionUtils.SetupLocomotion(self.gameObject, bia.transform); else mate.LookAt(bia.transform.position);
                    gun.KeepAiming(bia);
                    yield return 0f;
                    // Lúc này (Update của frame sau) xương còn giữ pose đã chỉnh của frame trước = pose người chơi vừa thấy.
                    float err = BarrelError(gun, ChestOf(bia));
                    // Như EnemyAttackAction / TeammateEngage: thân quay về mục tiêu trong 15° mới tính chuyện bắn.
                    if (NPCConditionUtils.HorizontalAngleTo(self.gameObject, bia.transform.position) > 15f) continue;
                    if (faceAt < 0f) faceAt = Time.time;
                    if (!gun.IsAimSettledOn(bia))
                    {
                        if (fired == 0 && Time.time - faceAt < 0.3f) unsettledErr = Mathf.Max(unsettledErr, err);
                        if (fired == 0 && Time.time - start > 0.5f && Time.time - start < 0.55f)
                        {
                            Animator an = self.GetComponentInChildren<Animator>();
                            var st = an.GetCurrentAnimatorStateInfo(1);
                            T.Log($"   [diag] {who} loạt {burst}: 0.5 s chưa sẵn sàng: lệch {err:0.0}°, AimError {gun.AimError:0.0}°, đã xoay {gun.AimTotal:0.0}°, weight {gun.AimCorrectionWeight:0.00}, thân lệch bia {NPCConditionUtils.HorizontalAngleTo(self.gameObject, bia.transform.position):0.0}°, upper {(st.IsName("Aim") ? "Aim" : st.IsName("Fire") ? "Fire" : st.shortNameHash.ToString())} chuyển {an.IsInTransition(1)}");
                        }
                        continue;
                    }
                    if (fired == 0)
                    {
                        waited = Mathf.Max(waited, Time.time - faceAt);
                        if (firstErr < 0f) firstErr = err;
                    }
                    if (!gun.Fire(bia, true, new BulletPayload { Damage = 0f, Accuracy = 1f, Shooter = self.gameObject })) continue;
                    worst = Mathf.Max(worst, err);
                    fired++;
                    shots++;
                    yield return 0.05f;
                    if (NPCBullet.LastHitCollider != null && NPCBullet.LastHitCollider.gameObject == bia) onTarget++;
                    yield return 0.15f;
                }
            }
            T.Log($"   {who}: nếu bắn ngay lúc vừa quay mặt (cách cũ) nòng lệch tới {unsettledErr:0.0}°; chờ nòng vào bia mất tối đa {waited:0.00} s");
            T.Check(shots >= 6, $"{who}: bắn được ({shots} phát)");
            T.Check(worst <= MaxShotError, $"{who}: mọi phát (kể cả phát đầu sau khi giơ súng) nòng chĩa vào bia (lệch tối đa {worst:0.0}°, phát đầu {firstErr:0.0}°)");
            T.Check(onTarget >= shots * 0.8f, $"{who}: đạn trúng bia ({onTarget}/{shots})");
            T.Check(waited <= 0.85f, $"{who}: không chờ quá lâu mới bắn ({waited:0.00} s)");
            gun.StopAiming();
        }
        Object.Destroy(bia);
    }
}
