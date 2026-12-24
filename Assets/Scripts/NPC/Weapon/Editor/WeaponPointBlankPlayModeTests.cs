using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using T = NPCPlayModeTests;
using W = WeaponLineOfFirePlayModeTests;

/// <summary>
/// Test Play Mode "Weapon.PointBlank": Teammate và Enemy đứng sát nhau (NPC của scene, chung object cha như lúc chơi).
/// 1. Đứng yên ngắm nhau ở 0.7 - 2.5 m: lưng không gập (tay lo phần chúc / ngẩng còn lại), nòng chưa vào người thì
///    IsAimSettledOn = false.
/// 2. AI thật, bắt đầu cách 0.7 / 1.0 / 1.3 m: tách ra khoảng cách bắn được, mọi viên đều bắn lúc nòng đang chĩa vào người
///    (không bắn xuống chân, không bắn khi nòng đã vượt qua người).
/// </summary>
[InitializeOnLoad]
public static class WeaponPointBlankPlayModeTests
{
    private const float MaxLean = 25f;       // lưng nghiêng tối đa lúc ngắm (độ, ngắm bình thường 7-16)
    private const float MaxShotError = 10f;  // nòng lệch ngực mục tiêu tối đa lúc bóp cò (độ)
    private const float Apart = 1.35f;       // coi như đã tách ra (m)

    static WeaponPointBlankPlayModeTests() => T.Register("Weapon.PointBlank", Run, 90f);

    [MenuItem("Tools/VR SWAT/Tests/Weapon - Point Blank")]
    private static void RunMenu() => T.Run("Weapon.PointBlank");

    internal class Shots { public int All, Bad, Low; public float Error, Lean; public string Worst = "-"; }
    internal static readonly Dictionary<Team, Shots> s_Shots = new();

    private static int s_Broken; // số lần đo gặp xương hỏng (NaN / vô cực)

    /// <summary>Lưng (hông -> cổ) nghiêng bao nhiêu độ so với phương đứng.</summary>
    internal static float Lean(Animator a)
    {
        float lean = Vector3.Angle(a.GetBoneTransform(HumanBodyBones.Neck).position - a.GetBoneTransform(HumanBodyBones.Hips).position, Vector3.up);
        if (!float.IsFinite(lean) || !float.IsFinite(a.GetBoneTransform(HumanBodyBones.LeftHand).position.x)) s_Broken++;
        return lean;
    }

    internal static float Pitch(Transform m) => Mathf.Asin(Mathf.Clamp(-m.forward.y, -1f, 1f)) * Mathf.Rad2Deg;

    private static float FlatDistance(GameObject a, GameObject b)
    {
        Vector3 d = a.transform.position - b.transform.position;
        return new Vector2(d.x, d.z).magnitude;
    }

    internal static void OnFired(NPC shooter, GameObject target)
    {
        if (!s_Shots.TryGetValue(shooter.Team, out Shots s)) s_Shots[shooter.Team] = s = new Shots();
        Transform m = shooter.GetComponentInChildren<NPCWeaponHolder>().Weapon.Muzzle;
        Vector3 to = W.Chest(target) - m.position;
        float error = Vector3.Angle(m.forward, to), lean = Lean(shooter.GetComponentInChildren<Animator>());
        s.All++;
        s.Lean = Mathf.Max(s.Lean, lean);
        if (m.position.y + m.forward.y * to.magnitude - target.transform.position.y < 0.6f) s.Low++;
        if (error > MaxShotError) s.Bad++;
        if (error <= s.Error) return;
        s.Error = error;
        s.Worst = $"cách {FlatDistance(shooter.gameObject, target):0.00} m, nòng chúc {Pitch(m):0}°, lưng {lean:0}°, súng tự báo lệch {shooter.GetComponentInChildren<NPCWeaponHolder>().AimError:0.0}°, t={Time.time:0.00}";
    }

    private static IEnumerator<float> Run()
    {
        s_Broken = 0;
        T.ShowTeammates();
        yield return 0.3f;
        Teammate mate = Teammate.Active.FirstOrDefault(t => t != null && !t.IsDead);
        NPC enemy = T.FirstSuspect();
        if (mate == null || enemy == null) { T.Fail("scene thiếu Teammate / Enemy"); yield break; }
        foreach (Teammate m in Teammate.Active.Where(m => m != null && m != mate).ToList()) m.gameObject.SetActive(false);
        foreach (NPC n in NPC.Active.Where(n => n != null && n != enemy && n.GetComponent<Teammate>() == null).ToList()) n.gameObject.SetActive(false);
        foreach (Hostage h in Hostage.Active.ToList()) h.gameObject.SetActive(false);
        foreach (SquadController c in Object.FindObjectsByType<SquadController>(FindObjectsSortMode.None)) c.enabled = false;
        if (NPCMorale.Of(enemy) != null) NPCMorale.Of(enemy).enabled = false;
        mate.Npc.SetMaxHealth(100000f);
        enemy.SetMaxHealth(100000f);
        GameObject a = mate.gameObject, b = enemy.gameObject;
        W.Freeze(a);
        W.Freeze(b);
        foreach (GameObject g in new[] { a, b })
        {
            if (g.TryGetComponent(out NPCIdleVariety idle)) idle.enabled = false;
            var weapon = new SerializedObject(g.GetComponentInChildren<NPCWeapon>()); // đạn vô hạn, chỉ trên object đang Play
            weapon.FindProperty("_spareMagazines").intValue = -1;
            weapon.ApplyModifiedPropertiesWithoutUndo();
        }
        NPCWeaponHolder gunA = a.GetComponentInChildren<NPCWeaponHolder>(), gunB = b.GetComponentInChildren<NPCWeaponHolder>();
        Animator animA = gunA.GetComponent<Animator>(), animB = gunB.GetComponent<Animator>();
        NavMeshAgent agent = a.GetComponent<NavMeshAgent>();
        if (!W.FindOpenPair(out Vector3 p, out Vector3 q)) { T.Fail("không có chỗ trống 5 m"); yield break; }
        Vector3 mid = (p + q) * 0.5f, dir = Vector3.ProjectOnPlane(q - p, Vector3.up).normalized;
        SurrenderKneelPlayModeTests.PlacePlayer(mid - dir * 40f);

        void Face(float d)
        {
            gunA.StopAiming();
            gunB.StopAiming();
            W.Place(a, mid - dir * d * 0.5f);
            W.Place(b, mid + dir * d * 0.5f);
            a.transform.rotation = Quaternion.LookRotation(dir);
            b.transform.rotation = Quaternion.LookRotation(-dir);
        }

        // 1. Đứng yên ngắm nhau.
        float worstLean = 0f;
        int badSettled = 0;
        foreach (float d in new[] { 0.7f, 0.85f, 1f, 1.2f, 1.3f, 1.4f, 2.5f })
        {
            Face(d);
            yield return 0.6f;
            float leanA = 0f, leanB = 0f, jumpA = 0f, lastA = -1f, errA = 0f;
            for (float t = 0f; t < 1.5f; t += Time.deltaTime)
            {
                TeammateNodeUtils.HoldAim(mate, agent, b);
                NPCActionUtils.SetupLocomotion(b, a.transform);
                gunB.KeepAiming(a);
                yield return 0f;
                float la = Lean(animA);
                leanA = Mathf.Max(leanA, la);
                leanB = Mathf.Max(leanB, Lean(animB));
                if (t > 1f)
                {
                    if (lastA >= 0f) jumpA = Mathf.Max(jumpA, Mathf.Abs(la - lastA));
                    lastA = la;
                    errA = Vector3.Angle(gunA.Weapon.Muzzle.forward, W.Chest(b) - gunA.Weapon.Muzzle.position);
                }
                if (t < 0.9f) continue;
                foreach ((NPCWeaponHolder gun, GameObject who) in new[] { (gunA, b), (gunB, a) })
                {
                    Transform m = gun.Weapon.Muzzle;
                    if (gun.IsAimSettledOn(who) && Vector3.Angle(m.forward, W.Chest(who) - m.position) > MaxShotError) badSettled++;
                }
            }
            T.Log($"   (thông tin) cách {FlatDistance(a, b):0.00} m: lưng Teammate {leanA:0}°, Enemy {leanB:0}°, giật {jumpA:0.0}°/frame, nòng Teammate chúc {Pitch(gunA.Weapon.Muzzle):0}°, lệch ngực {errA:0}°, sẵn sàng bắn {gunA.IsAimSettledOn(b)}");
            worstLean = Mathf.Max(worstLean, leanA, leanB);
        }
        T.Check(worstLean <= MaxLean, $"đứng yên ngắm nhau: lưng không gập ({worstLean:0}° <= {MaxLean}°)");
        T.Check(badSettled == 0, $"nòng lệch quá {MaxShotError}° thì chưa được bắn ({badSettled} lần sai)");

        // 2. AI thật.
        NPCWeaponHolder.AnyFired += OnFired;
        try
        {
            foreach (float d in new[] { 0.7f, 1f, 1.3f })
            {
                Face(d);
                s_Shots.Clear();
                enemy.StandUp();
                yield return 0.4f;
                foreach (GameObject g in new[] { a, b }) g.GetComponent<Unity.Behavior.BehaviorGraphAgent>().enabled = true;
                enemy.NotifyAttackedBy(a);
                float apartAt = -1f, start = Time.time;
                var track = new List<string>();
                float nextLog = 0f;
                while (Time.time - start < 6f)
                {
                    yield return 0f;
                    float dist = FlatDistance(a, b);
                    if (apartAt < 0f && dist >= Apart) apartAt = Time.time - start;
                    if (Time.time < nextLog) continue;
                    nextLog = Time.time + 0.75f;
                    track.Add($"{dist:0.0}");
                }
                foreach (GameObject g in new[] { a, b }) g.GetComponent<Unity.Behavior.BehaviorGraphAgent>().enabled = false;
                int all = s_Shots.Values.Sum(s => s.All), bad = s_Shots.Values.Sum(s => s.Bad), low = s_Shots.Values.Sum(s => s.Low);
                foreach (KeyValuePair<Team, Shots> s in s_Shots)
                    T.Log($"   (thông tin) AI từ {d:0.0} m, {s.Key}: bắn {s.Value.All}, lệch > {MaxShotError}°: {s.Value.Bad}, vào chân {s.Value.Low}, lưng tối đa lúc bắn {s.Value.Lean:0}°, lệch nhất {s.Value.Error:0}° ({s.Value.Worst})");
                T.Log($"   (thông tin) khoảng cách mỗi 0.75 s: {string.Join(" ", track)}");
                T.Check(apartAt >= 0f && apartAt < 3.5f, $"AI từ {d:0.0} m: tách ra >= {Apart} m (sau {apartAt:0.0} s)");
                T.Check(bad == 0 && low == 0, $"AI từ {d:0.0} m: không viên nào bắn xuống chân / bắn lúc nòng lệch ({bad} lệch, {low} vào chân / {all})");
                T.Check(all >= 3, $"AI từ {d:0.0} m: vẫn bắn được nhau ({all} viên)");
                T.Check(s_Shots.Count == 0 || s_Shots.Values.Max(s => s.Lean) <= MaxLean, $"AI từ {d:0.0} m: lúc bắn lưng không gập ({(s_Shots.Count == 0 ? 0f : s_Shots.Values.Max(s => s.Lean)):0}°)");
            }
        }
        finally { NPCWeaponHolder.AnyFired -= OnFired; }

        // 3. Enemy áp sát người chơi (đứng yên).
        GameObject player = PlayerRig.Player;
        if (player == null) { T.Fail("không có người chơi"); yield break; }
        if (player.TryGetComponent(out SwatPlayerHealth health)) health.Invulnerable = true;
        a.SetActive(false);
        Face(1f);
        SurrenderKneelPlayModeTests.PlacePlayer(mid - dir * 0.5f);
        enemy.StandUp();
        s_Shots.Clear();
        yield return 0.4f;
        float ToPlayer()
        {
            Vector3 d = b.transform.position - PlayerRig.Head.position;
            return new Vector2(d.x, d.z).magnitude;
        }
        NPCWeaponHolder.AnyFired += OnFired;
        float away = -1f, began = Time.time, lean = 0f, near = ToPlayer();
        b.GetComponent<Unity.Behavior.BehaviorGraphAgent>().enabled = true;
        enemy.JoinFight(player);
        while (Time.time - began < 6f)
        {
            yield return 0f;
            lean = Mathf.Max(lean, Lean(animB));
            if (away < 0f && ToPlayer() >= Apart) away = Time.time - began;
        }
        NPCWeaponHolder.AnyFired -= OnFired;
        Shots e = s_Shots.TryGetValue(enemy.Team, out Shots found) ? found : new Shots();
        T.Log($"   (thông tin) Enemy sát người chơi: từ {near:0.00} m tới {ToPlayer():0.00} m, bắn {e.All}, lệch {e.Bad}, vào chân {e.Low}, lưng tối đa {lean:0}°, lệch nhất {e.Error:0}° ({e.Worst})");
        T.Check(away >= 0f && away < 3.5f, $"Enemy sát người chơi 1.0 m: tách ra >= {Apart} m (sau {away:0.0} s)");
        T.Check(e.Bad == 0 && e.Low == 0 && lean <= MaxLean, $"Enemy sát người chơi: không bắn lệch / xuống chân ({e.Bad + e.Low}/{e.All}), lưng {lean:0}° <= {MaxLean}°");
        T.Check(e.All >= 1, $"Enemy sát người chơi: vẫn bắn được ({e.All} viên)");
        T.Check(s_Broken == 0, $"xương không bị hỏng số ({s_Broken} frame NaN)");
    }
}
