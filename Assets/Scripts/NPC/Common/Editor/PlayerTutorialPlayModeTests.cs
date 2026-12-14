using System;
using System.Collections.Generic;
using System.Reflection;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using VRSwat.Doors;
using VRSwat.Tutorial;
using T = NPCPlayModeTests;
using Object = UnityEngine.Object;

/// <summary>
/// Test Play Mode cho người chơi và hệ thống hướng dẫn (chỉ gọi API công khai, đọc vài field private bằng reflection;
/// mọi thứ sinh ra chỉ sống trong Play Mode, không sửa scene / prefab):
/// Player.Weapons  : 3 khẩu súng (prefab) bắn trúng bia, trừ đạn, hết đạn thì bắn khô, nạp lại thì bắn được.
/// Player.Grenade  : lựu đạn chưa rút chốt thả ra không nổ; rút chốt + thả thì nổ sau thời gian kíp, gây sát thương,
///                   phát sự kiện nổ (lựu đạn nổ / lựu đạn choáng).
/// Player.Shout    : hô hàng phát sự kiện với bán kính 15 m, có thời gian hồi 1 s.
/// Player.Health   : người chơi trúng đạn mất máu, hồi máu, máu về 0 thì chết.
/// Player.Crouch   : hạ đầu xuống dưới 75% chiều cao đứng thì nhận là ngồi, đứng lên thì hết.
/// Player.Lockpick : cầm bộ phá khóa chĩa vào ổ khóa, giữ cò khoảng 4 s thì cửa mở khóa.
/// Player.Breach   : thuốc nổ chưa dán không nổ; dán vào ổ trên cửa rồi kích nổ thì cửa bị phá.
/// Tutorial.Flow   : nạp scene hướng dẫn, đủ 9 phòng, bắt đầu ở phòng 1; xong phòng thì mở khóa cửa ra,
///                   bước vào vùng vào của phòng sau thì phòng sau bắt đầu, chỉ bật nội dung các phòng lân cận.
/// Tutorial.Targets: bia đèn chỉ đếm đúng loại súng, đủ phát thì hoàn thành; bia bật bị bắn thì đổ.
/// </summary>
[InitializeOnLoad]
public static class PlayerTutorialPlayModeTests
{
    private const string TutorialScene = "Assets/Scenes/Duong's Scene.unity";
    private static readonly Vector3 Sky = new Vector3(0f, 300f, 0f);   // khoảng trống trên cao, không đụng scene

    static PlayerTutorialPlayModeTests()
    {
        T.Register("Player.Weapons", Weapons, 60f);
        T.Register("Player.Grenade", Grenade, 40f);
        T.Register("Player.Shout", Shout, 20f);
        T.Register("Player.Health", Health, 20f);
        T.Register("Player.Crouch", Crouch, 20f);
        T.Register("Player.Lockpick", Lockpick, 30f);
        T.Register("Player.Breach", Breach, 30f);
        T.Register("Tutorial.Flow", TutorialFlow, 120f);
        T.Register("Tutorial.Targets", TutorialTargets, 60f);
    }

    // ---------------- helpers ----------------

    private static TF Field<TF>(object o, string name)
    {
        for (Type t = o.GetType(); t != null; t = t.BaseType)
        {
            FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (f != null) return (TF)f.GetValue(o);
        }
        return default;
    }

    private static GameObject Spawn(string path, Vector3 pos)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null) return null;
        GameObject go = Object.Instantiate(prefab, pos, Quaternion.identity);
        go.name = "PlayerTest_" + prefab.name;
        foreach (Rigidbody rb in go.GetComponentsInChildren<Rigidbody>()) { rb.isKinematic = true; rb.useGravity = false; }
        return go;
    }

    private static DamageableTarget MakeTarget(Vector3 pos, int layer, float size = 1f)
    {
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = "PlayerTest_Target";
        cube.layer = layer;
        cube.transform.position = pos;
        cube.transform.localScale = Vector3.one * size;
        return cube.AddComponent<DamageableTarget>();
    }

    private static int FirstLayer(LayerMask mask)
    {
        for (int i = 0; i < 32; i++) if ((mask.value & (1 << i)) != 0) return i;
        return 0;
    }

    private static void Aim(Gun gun, Vector3 target, float distance)
    {
        Transform muzzle = Field<Transform>(gun, "muzzlePoint");
        if (muzzle == null) muzzle = gun.transform;
        Vector3 dir = (target - muzzle.position).normalized;
        gun.transform.rotation = Quaternion.FromToRotation(muzzle.forward, dir) * gun.transform.rotation;
        gun.transform.position += (target - dir * distance) - muzzle.position;
    }

    /// <summary>Ngắm bia trong scene từ phía không bị vật khác che (thử 6 hướng ngang/dọc quanh bia).</summary>
    private static void AimClear(Gun gun, Vector3 aim, Transform targetRoot, float distance = 1.5f)
    {
        Transform t = targetRoot;
        foreach (Vector3 n in new[] { t.forward, -t.forward, t.right, -t.right, t.up, -t.up })
        {
            Vector3 from = aim + n * distance;
            if (Physics.Raycast(from, -n, out RaycastHit hit, distance + 0.5f, ~0, QueryTriggerInteraction.Ignore)
                && hit.collider.transform.IsChildOf(targetRoot))
            {
                Aim(gun, aim, distance);
                Transform muzzle = Field<Transform>(gun, "muzzlePoint") ?? gun.transform;
                gun.transform.rotation = Quaternion.FromToRotation(muzzle.forward, -n) * gun.transform.rotation;
                gun.transform.position += from - muzzle.position;
                return;
            }
        }
        Aim(gun, aim, distance);
    }

    private static void PullTrigger(XRBaseInteractable g)
    {
        g.activated.Invoke(new ActivateEventArgs());
        g.deactivated.Invoke(new DeactivateEventArgs());
    }

    private static XRInteractionManager Manager()
    {
        XRInteractionManager m = Object.FindAnyObjectByType<XRInteractionManager>();
        if (m == null) m = new GameObject("PlayerTest_InteractionManager").AddComponent<XRInteractionManager>();
        return m;
    }

    private static XROrigin Origin() => Object.FindAnyObjectByType<XROrigin>();

    /// <summary>Lắp băng đạn (prefab theo loại súng) vào ổ băng đạn (socket) của súng, như người chơi tra băng vào.</summary>
    private static bool InsertMagazine(GameObject gunRoot, Gun gun)
    {
        string path = gun.Type.ToString().Contains("Pistol") ? "Assets/Prefabs/MagPistol.prefab"
                    : gun.Type.ToString().Contains("Rifle") ? "Assets/Prefabs/RifleMagazine.prefab" : null;
        if (path == null) return false;
        XRSocketInteractor socket = null;
        foreach (XRSocketInteractor s in gunRoot.GetComponentsInChildren<XRSocketInteractor>(true))
            if (s.name.Contains("Magazine")) socket = s;
        if (socket == null) return false;
        GameObject mag = Spawn(path, socket.transform.position);
        var grab = mag != null ? mag.GetComponent<XRBaseInteractable>() : null;
        if (grab == null) return false;
        Manager().SelectEnter((IXRSelectInteractor)socket, (IXRSelectInteractable)grab);
        return true;
    }

    // ---------------- Player.Weapons ----------------

    private static IEnumerator<float> Weapons()
    {
        var hits = new List<GameObject>();
        Action<Gun, GameObject, RaycastHit> onShoot = (g, go, h) => hits.Add(go);
        ObserverManager.Register(CONST.PLAYER_SHOOT_TARGET, onShoot);
        string[] prefabs = { "Assets/Prefabs/Pistol.prefab", "Assets/Prefabs/Rifle h .prefab", "Assets/Prefabs/Shotgun.prefab" };
        int k = 0;
        foreach (string path in prefabs)
        {
            Vector3 basePos = Sky + Vector3.right * (k++ * 20f);
            GameObject go = Spawn(path, basePos);
            if (!T.Check(go != null, $"{path}: có prefab")) continue;
            Gun gun = go.GetComponentInChildren<Gun>();
            GunAmmoManager ammo = go.GetComponentInChildren<GunAmmoManager>();
            XRBaseInteractable grab = gun != null ? gun.GetComponent<XRBaseInteractable>() : null;
            string label = gun != null ? gun.Type.ToString() : path;
            if (!T.Check(gun != null && ammo != null && grab != null, $"{label}: có Gun + GunAmmoManager + XR Grab")) continue;
            yield return 0.3f;
            InsertMagazine(go, gun);
            yield return 0.3f;

            if (!ammo.IsChambered && ammo.HasAmmo) ammo.CycleAction();
            T.Check(ammo.TotalAmmo > 0, $"{label}: lấy ra có đạn ({ammo.CurrentAmmo} trong băng, lên nòng {ammo.IsChambered})");

            DamageableTarget target = MakeTarget(basePos + Vector3.forward * 6f, FirstLayer(Field<LayerMask>(gun, "hittableLayers")), 1.5f);
            float hp0 = target.CurrentHealth;
            int before = ammo.TotalAmmo;
            hits.Clear();
            Aim(gun, target.transform.position, 4f);
            PullTrigger(grab);
            yield return 0.3f;
            T.Check(ammo.TotalAmmo == before - 1, $"{label}: bắn 1 phát trừ 1 viên ({before} -> {ammo.TotalAmmo})");
            T.Check(hits.Contains(target.gameObject), $"{label}: tia đạn trúng bia, phát sự kiện bắn trúng ({hits.Count} tia)");
            T.Check(target.CurrentHealth < hp0, $"{label}: bia mất máu ({hp0:0} -> {target.CurrentHealth:0})");

            // bắn hết đạn (khóa nòng / pump được mô phỏng bằng CycleAction khi súng không tự lên đạn)
            for (int i = 0; i < 200 && ammo.TotalAmmo > 0; i++)
            {
                if (!ammo.IsChambered) ammo.CycleAction();
                Aim(gun, target.transform.position, 4f);
                PullTrigger(grab);
                yield return 0.05f;
            }
            T.Check(ammo.TotalAmmo == 0, $"{label}: bắn hết đạn");
            hits.Clear();
            PullTrigger(grab);
            yield return 0.2f;
            T.Check(hits.Count == 0 && ammo.TotalAmmo == 0, $"{label}: hết đạn thì bóp cò không bắn ra (bắn khô)");

            // nạp lại
            Magazine mag = Field<Magazine>(ammo, "currentMagazine");
            if (mag == null) foreach (Magazine m in Magazine.ActiveMagazines) if (m != null && m.transform.IsChildOf(go.transform)) mag = m;
            if (mag == null) foreach (Magazine m in go.GetComponentsInChildren<Magazine>(true)) mag = m;
            if (mag != null)
            {
                mag.Refill();
                ammo.CycleAction();
                T.Check(ammo.IsChambered && ammo.HasAmmo, $"{label}: nạp lại băng và lên đạn ({ammo.CurrentAmmo} viên)");
                int b2 = ammo.TotalAmmo;
                Aim(gun, target.transform.position, 4f);
                PullTrigger(grab);
                yield return 0.2f;
                T.Check(ammo.TotalAmmo == b2 - 1, "{label}: sau khi nạp bắn được tiếp".Replace("{label}", label));
            }
            else if (ammo.TryAddRoundToMagazine())
            {
                ammo.CycleAction();
                T.Check(ammo.IsChambered, $"{label}: nạp từng viên vào ống đạn và lên đạn");
            }
            else T.Fail($"{label}: không tìm được băng đạn / ống đạn để nạp lại");
            Object.Destroy(go);
            Object.Destroy(target.gameObject);
        }
        ObserverManager.Unregister(CONST.PLAYER_SHOOT_TARGET, onShoot);
    }

    // ---------------- Player.Grenade ----------------

    private static IEnumerator<float> Grenade()
    {
        foreach ((string path, bool flash) in new[] { ("Assets/Prefabs/VRGrenade.prefab", false), ("Assets/Prefabs/FlashGrenade.prefab", true) })
        {
            Vector3 pos = Sky + (flash ? Vector3.right * 30f : Vector3.zero);
            GameObject go = Spawn(path, pos);
            VRGrenade g = go != null ? go.GetComponent<VRGrenade>() : null;
            string label = flash ? "Lựu đạn choáng" : "Lựu đạn nổ";
            if (!T.Check(g != null, $"{label}: có prefab VRGrenade")) continue;
            T.Check(g.IsFlashbang == flash, $"{label}: đúng loại (IsFlashbang {g.IsFlashbang})");
            var grab = go.GetComponent<XRBaseInteractable>();
            float fuse = Field<float>(g, "fuseTime");
            DamageableTarget near = MakeTarget(pos + Vector3.right * 1.5f, FirstLayer(Field<LayerMask>(g, "hittableLayers")), 0.5f);
            float hp0 = near.CurrentHealth;

            Vector3? exploded = null;
            Action<Vector3> onBoom = p => exploded = p;
            string evt = flash ? CONST.FLASHBANG_EXPLODED : CONST.FRAG_EXPLODED;
            ObserverManager.Register(evt, onBoom);

            grab.selectExited.Invoke(new SelectExitEventArgs());   // thả tay khi chưa rút chốt
            yield return fuse + 0.5f;
            T.Check(g != null && exploded == null, $"{label}: chưa rút chốt thì thả ra không nổ");

            GrenadePin pin = go.GetComponentInChildren<GrenadePin>();
            if (pin != null) pin.ForcePull(); else g.OnPinPulled();
            T.Check(g.PinPulled, $"{label}: rút chốt");
            float t0 = Time.time;
            grab.selectExited.Invoke(new SelectExitEventArgs());   // ném (thả tay)
            yield return fuse * 0.5f;
            T.Check(exploded == null, $"{label}: chưa nổ trước thời gian kíp ({fuse:0.#} s)");
            yield return fuse * 0.5f + 0.6f;
            T.Check(exploded.HasValue, $"{label}: nổ sau thời gian kíp, phát sự kiện {evt}");
            T.Check(go == null, $"{label}: quả lựu đạn biến mất sau khi nổ");
            if (!flash) T.Check(near.CurrentHealth < hp0, $"{label}: vật ở gần mất máu ({hp0:0} -> {near.CurrentHealth:0})");
            ObserverManager.Unregister(evt, onBoom);
            Object.Destroy(near.gameObject);
        }
    }

    // ---------------- Player.Shout ----------------

    private static IEnumerator<float> Shout()
    {
        PlayerShout shout = Object.FindAnyObjectByType<PlayerShout>();
        if (shout == null)
        {
            XROrigin o = Origin();
            GameObject host = o != null ? o.gameObject : Camera.main != null ? Camera.main.gameObject : new GameObject("PlayerTest_Shout");
            shout = host.AddComponent<PlayerShout>();
        }
        float radius = -1f, wall = -1f;
        int heard = 0;
        Action<Vector3, float, float> h = (p, r, w) => { heard++; radius = r; wall = w; };
        PlayerShout.Shouted += h;
        yield return 0.2f;
        int n = shout.Shout();
        T.Check(n >= 0 && heard == 1, $"Hô hàng: phát lệnh (số NPC chịu đầu hàng {n})");
        T.Check(Mathf.Approximately(radius, 15f) && Mathf.Approximately(wall, 5f), $"Hô hàng: bán kính nghe {radius:0.#} m, xuyên tường {wall:0.#} m");
        T.Check(shout.Shout() == -1 && heard == 1, "Hô liên tục: bị chặn trong thời gian hồi");
        yield return 1.1f;
        T.Check(shout.Shout() >= 0 && heard == 2, "Hết thời gian hồi (1 s): hô được tiếp");
        PlayerShout.Shouted -= h;
    }

    // ---------------- Player.Health ----------------

    private static IEnumerator<float> Health()
    {
        SwatPlayerHealth hp = SwatPlayerHealth.Instance != null ? SwatPlayerHealth.Instance : SwatPlayerHealth.EnsureOnPlayer();
        if (!T.Check(hp != null, "người chơi có SwatPlayerHealth")) yield break;
        hp.Invulnerable = false;
        float max = hp.MaxHealth;
        hp.Heal(max);
        yield return 0.1f;
        T.Check(Mathf.Approximately(hp.Health, max), $"máu đầy {hp.Health:0}/{max:0}");
        hp.ApplyDamage(new DamageInfo { Amount = 20f, Type = DamageType.Bullet, Zone = HitZone.Torso, ZoneKnown = true });
        float afterHit = hp.Health;
        T.Check(afterHit < max && afterHit > 0f, $"trúng đạn vào thân: mất máu ({max:0} -> {afterHit:0}, áo giáp giảm sát thương)");
        hp.Heal(10f);
        T.Check(hp.Health > afterHit, $"hồi máu ({afterHit:0} -> {hp.Health:0})");
        bool died = false;
        Action<SwatPlayerHealth> onDied = p => died = true;
        SwatPlayerHealth.Died += onDied;
        for (int i = 0; i < 50 && !hp.IsDead; i++)
            hp.ApplyDamage(new DamageInfo { Amount = 100f, Type = DamageType.Bullet, Zone = HitZone.Head, ZoneKnown = true });
        yield return 0.3f;
        T.Check(hp.IsDead && hp.Health <= 0f, "máu về 0: người chơi chết");
        T.Check(died, "phát sự kiện người chơi chết");
        SwatPlayerHealth.Died -= onDied;
    }

    // ---------------- Player.Crouch ----------------

    private static IEnumerator<float> Crouch()
    {
        CrouchDetector cd = Object.FindAnyObjectByType<CrouchDetector>();
        XROrigin o = Origin();
        if (!T.Check(cd != null && o != null && o.Camera != null, "XR Origin có CrouchDetector")) yield break;
        Transform cam = o.Camera.transform;
        foreach (Behaviour b in cam.GetComponents<Behaviour>())
            if (b.GetType().Name.Contains("TrackedPoseDriver")) b.enabled = false;   // giả lập đầu người chơi
        int changes = 0;
        cd.OnCrouchChanged.AddListener(_ => changes++);
        // Đặt đầu ở độ cao h (tính trong không gian XR Origin, như CrouchDetector đọc)
        void Head(float h) => cam.localPosition += Vector3.up * (h - cd.CurrentHeight);
        const float stand = 1.7f;
        Head(stand);
        cd.Recalibrate();
        yield return 0.3f;
        T.Check(!cd.IsCrouching, $"đứng thẳng ({cd.CurrentHeight:0.00} m, chiều cao đứng {cd.StandingHeight:0.00} m): không ngồi");
        Head(stand * 0.6f);
        yield return 0.3f;
        T.Check(cd.IsCrouching, $"hạ đầu xuống {cd.CurrentHeight:0.00} m (< 75% của {cd.StandingHeight:0.00} m): nhận là ngồi");
        Head(stand);
        yield return 0.3f;
        T.Check(!cd.IsCrouching, "đứng lên: hết ngồi");
        T.Check(changes >= 2, $"phát sự kiện đổi tư thế ({changes} lần)");
    }

    // ---------------- Player.Lockpick ----------------

    private static DoorController PickDoor(Func<DoorController, bool> ok = null)
    {
        foreach (DoorController d in DoorController.All) if (d != null && d.isActiveAndEnabled && (ok == null || ok(d))) return d;
        return null;
    }

    private static IEnumerator<float> Lockpick()
    {
        DoorController door = PickDoor();
        if (!T.Check(door != null, "scene có cửa")) yield break;
        if (door.State != DoorState.Locked) { door.ResetDoor(); door.Lock(); }
        yield return 0.3f;
        T.Check(door.State == DoorState.Locked, $"cửa đang khóa ({door.name})");

        GameObject go = Spawn("Assets/Prefabs/Lockpick.prefab", Sky);
        LockpickKit kit = go != null ? go.GetComponentInChildren<LockpickKit>() : null;
        if (!T.Check(kit != null, "có prefab bộ phá khóa")) yield break;
        var grab = kit.GetComponent<XRBaseInteractable>();
        Transform tip = Field<Transform>(kit, "tip") ?? kit.transform;
        Vector3 tipFwd = Field<Vector3>(kit, "tipForward");
        Vector3 lockPos = door.LockPoint.position;
        Vector3 approach = (lockPos - Camera.main.transform.position); approach.y = 0f;
        if (approach.sqrMagnitude < 0.01f) approach = -door.transform.forward;
        approach.Normalize();
        kit.transform.rotation = Quaternion.FromToRotation(tip.rotation * tipFwd, approach) * kit.transform.rotation;
        kit.transform.position += (lockPos - approach * 0.05f) - tip.position;

        // "Tay" giữ bộ phá khóa: một socket đặt đúng chỗ điểm cầm, để XRI coi là đang được cầm
        Transform attach = grab is XRGrabInteractable xg && xg.attachTransform != null ? xg.attachTransform : kit.transform;
        var hand = new GameObject("PlayerTest_Hand");
        hand.transform.SetPositionAndRotation(attach.position, attach.rotation);
        var socket = hand.AddComponent<XRSocketInteractor>();
        socket.showInteractableHoverMeshes = false;
        yield return 0.1f;
        Manager().SelectEnter((IXRSelectInteractor)socket, (IXRSelectInteractable)grab);
        yield return 0.2f;
        T.Check(kit.IsHeld, "cầm bộ phá khóa");
        T.Check(Vector3.Distance(tip.position, lockPos) < 0.15f, $"mũi bộ phá khóa sát ổ khóa ({Vector3.Distance(tip.position, lockPos):0.00} m)");

        bool unlocked = false;
        kit.Unlocked += (k, d) => unlocked = true;
        grab.activated.Invoke(new ActivateEventArgs());   // giữ cò
        yield return 1.5f;
        T.Check(kit.IsPicking && kit.Progress > 0.2f && kit.Progress < 0.8f, $"đang phá khóa, tiến trình {kit.Progress:P0}");
        T.Check(door.State == DoorState.Locked, "chưa đủ thời gian: cửa vẫn khóa");
        grab.deactivated.Invoke(new DeactivateEventArgs());   // nhả cò giữa chừng
        float p1 = kit.Progress;
        yield return 0.2f;
        T.Check(kit.Progress < p1 && kit.Progress > 0f, $"nhả cò: tiến trình giảm dần, không mất hết ({p1:P0} -> {kit.Progress:P0})");
        grab.activated.Invoke(new ActivateEventArgs());
        yield return 5f;
        T.Check(unlocked && door.State != DoorState.Locked, $"giữ cò đủ lâu: cửa được mở khóa ({door.State})");
        grab.deactivated.Invoke(new DeactivateEventArgs());
        Object.Destroy(hand);
        Object.Destroy(go);
    }

    // ---------------- Player.Breach ----------------

    private static IEnumerator<float> Breach()
    {
        ChargeMount mount = null;
        foreach (ChargeMount m in Object.FindObjectsByType<ChargeMount>(FindObjectsSortMode.None))
            if (m.isActiveAndEnabled && m.Door != null) { mount = m; break; }
        if (!T.Check(mount != null, "scene có cửa với ổ dán thuốc nổ")) yield break;
        DoorController door = mount.Door;
        if (door.State != DoorState.Locked) { door.ResetDoor(); door.Lock(); }
        yield return 0.3f;

        GameObject go = Spawn("Assets/Prefabs/explosive.prefab", mount.transform.position + Vector3.up * 0.5f);
        BreachCharge charge = go != null ? go.GetComponentInChildren<BreachCharge>() : null;
        if (!T.Check(charge != null, "có prefab thuốc nổ")) yield break;
        T.Check(!charge.Detonate() && charge != null, "chưa dán vào cửa: bấm kíp không nổ");
        bool detonated = false;
        charge.Detonated += c => detonated = true;
        Manager().SelectEnter((IXRSelectInteractor)mount, (IXRSelectInteractable)charge.GetComponent<XRBaseInteractable>());
        yield return 0.3f;
        T.Check(charge.IsPlaced && charge.MountedDoor == door, "dán thuốc nổ vào ổ trên cửa");
        T.Check(charge.Detonate(), "bấm kíp: thuốc nổ nhận lệnh");
        yield return Field<float>(charge, "detonateDelay") + 0.5f;
        T.Check(detonated, "thuốc nổ phát nổ");
        T.Check(door.State == DoorState.Breached, $"cửa bị phá ({door.State})");
    }

    // ---------------- Tutorial ----------------

    private static bool s_TutorialLoaded;

    private static IEnumerator<float> LoadTutorial()
    {
        s_TutorialLoaded = false;
        if (Object.FindAnyObjectByType<TutorialManager>() != null) { s_TutorialLoaded = true; yield break; }
        EditorSceneManager.LoadSceneInPlayMode(TutorialScene, new LoadSceneParameters(LoadSceneMode.Single));
        for (int i = 0; i < 40 && TutorialManager.Instance == null; i++) yield return 0.25f;
        yield return 2f;
        s_TutorialLoaded = TutorialManager.Instance != null;
    }

    private static void Teleport(XROrigin o, Vector3 headPos)
    {
        var cc = o.GetComponent<CharacterController>();
        if (cc) cc.enabled = false;
        o.MoveCameraToWorldLocation(headPos);
        if (cc) cc.enabled = true;
    }

    private static IEnumerator<float> TutorialFlow()
    {
        IEnumerator<float> load = LoadTutorial();
        while (load.MoveNext()) yield return load.Current;
        if (!T.Check(s_TutorialLoaded, $"nạp scene hướng dẫn ({SceneManager.GetActiveScene().name})")) yield break;
        TutorialManager tm = TutorialManager.Instance;
        TutorialRoomBase[] rooms = Field<TutorialRoomBase[]>(tm, "rooms");
        int radius = Field<int>(tm, "keepActiveRadius");
        XROrigin o = Origin();
        T.Check(rooms != null && rooms.Length == 9, $"đủ 9 phòng hướng dẫn ({rooms?.Length})");
        int start = Mathf.Clamp(Field<int>(tm, "startRoom"), 0, rooms.Length - 1);
        T.Check(tm.CurrentRoom == rooms[start], $"bắt đầu ở phòng cấu hình Start Room = {start + 1} ({tm.CurrentRoom?.title})");
        bool prevDone = true;
        for (int j = 0; j < start; j++) prevDone &= rooms[j].IsComplete;
        T.Check(prevDone, $"các phòng trước phòng bắt đầu được coi là đã xong ({start} phòng)");
        T.Check(Narrator.Instance != null, "có người dẫn chuyện (Narrator)");

        int titleOk = 0, doorOk = 0, enterOk = 0, contentOk = 0, doors = 0;
        for (int i = start; i < rooms.Length; i++)
        {
            TutorialRoomBase r = rooms[i];
            if (tm.CurrentRoom != r) { T.Fail($"phòng {i + 1} chưa bắt đầu (đang ở {tm.CurrentRoom?.title})"); break; }
            bool windowOk = true;
            for (int j = 0; j < rooms.Length; j++)
                if (rooms[j].content && rooms[j].content.activeSelf != (Mathf.Abs(j - i) <= radius)) windowOk = false;
            if (windowOk) contentOk++;
            if (!string.IsNullOrEmpty(r.title)) titleOk++;
            DoorState? before = r.exitDoor ? r.exitDoor.State : (DoorState?)null;
            r.CompleteInstantly();
            yield return 0.3f;
            if (r.exitDoor)
            {
                doors++;
                if (r.IsComplete && r.exitDoor.State != DoorState.Locked) doorOk++;
                else T.Log($"  phòng {i + 1}: cửa ra {before} -> {r.exitDoor.State}");
            }
            if (i + 1 >= rooms.Length) break;
            TutorialArea area = rooms[i + 1].entryArea;
            if (area && o) Teleport(o, area.transform.position);
            yield return 0.6f;
            if (tm.CurrentRoom == rooms[i + 1]) enterOk++;
        }
        int n = rooms.Length - start;
        T.Check(titleOk == n, $"mỗi phòng có tiêu đề trên bảng hướng dẫn ({titleOk}/{n})");
        T.Check(doors > 0 && doorOk == doors, $"xong phòng thì cửa ra được mở khóa ({doorOk}/{doors})");
        T.Check(enterOk == n - 1, $"bước vào vùng vào của phòng sau thì phòng sau bắt đầu ({enterOk}/{n - 1})");
        T.Check(contentOk == n, $"chỉ bật nội dung phòng hiện tại và phòng kề bên ({contentOk}/{n})");
        T.Check(rooms[rooms.Length - 1].IsComplete, "hoàn thành phòng cuối");
    }

    private static IEnumerator<float> TutorialTargets()
    {
        IEnumerator<float> load = LoadTutorial();
        while (load.MoveNext()) yield return load.Current;
        if (!T.Check(s_TutorialLoaded, "nạp scene hướng dẫn")) yield break;

        LightTarget light = Object.FindAnyObjectByType<LightTarget>(FindObjectsInactive.Include);
        GameObject pistolGo = Spawn("Assets/Prefabs/Pistol.prefab", Sky);
        GameObject rifleGo = Spawn("Assets/Prefabs/Rifle h .prefab", Sky + Vector3.right * 5f);
        Gun pistol = pistolGo.GetComponentInChildren<Gun>(), rifle = rifleGo.GetComponentInChildren<Gun>();
        InsertMagazine(pistolGo, pistol);
        InsertMagazine(rifleGo, rifle);
        yield return 0.3f;
        foreach (Gun g in new[] { pistol, rifle })
        {
            GunAmmoManager a = g.GetComponent<GunAmmoManager>() ?? g.GetComponentInChildren<GunAmmoManager>();
            if (a != null && !a.IsChambered && a.HasAmmo) a.CycleAction();
        }
        yield return 0.3f;
        if (T.Check(light != null, "phòng 2 có bia đèn"))
        {
            light.gameObject.SetActive(true);
            light.ResetTarget();
            light.Arm(rifle.Type);
            Collider c = light.GetComponentInChildren<Collider>();
            Vector3 aim = c != null ? c.bounds.center : light.transform.position;
            AimClear(pistol, aim, light.transform);
            PullTrigger(pistol.GetComponent<XRBaseInteractable>());
            yield return 0.3f;
            T.Check(light.Hits == 0, $"bia đèn chỉ nhận súng trường: bắn bằng súng lục không tính ({light.Hits}/{light.HitsRequired})");
            int need = light.HitsRequired;
            GunAmmoManager ra = rifle.GetComponent<GunAmmoManager>() ?? rifle.GetComponentInChildren<GunAmmoManager>();
            for (int i = 0; i < need + 5 && !light.IsCompleted; i++)
            {
                if (ra != null && !ra.IsChambered) ra.CycleAction();
                AimClear(rifle, aim, light.transform);
                PullTrigger(rifle.GetComponent<XRBaseInteractable>());
                yield return 0.25f;
            }
            T.Check(light.IsCompleted && light.Hits >= need, $"bắn đúng súng đủ {need} phát: bia hoàn thành, đèn sáng hết ({light.Hits}/{need})");
            light.Disarm();
        }

        PopUpTarget pop = Object.FindAnyObjectByType<PopUpTarget>(FindObjectsInactive.Include);
        if (T.Check(pop != null, "phòng 3 có bia bật"))
        {
            pop.gameObject.SetActive(true);
            yield return 0.2f;
            bool knocked = false;
            pop.Knocked += () => knocked = true;
            pop.PopUp(10f);
            yield return 1.5f;
            T.Check(pop.IsUp, "bia bật dựng lên");
            Collider c = null;
            foreach (Collider cc in pop.GetComponentsInChildren<Collider>()) if (!cc.isTrigger) c = cc;
            Vector3 aim = c != null ? c.bounds.center : pop.transform.position;
            GunAmmoManager ra = rifle.GetComponent<GunAmmoManager>() ?? rifle.GetComponentInChildren<GunAmmoManager>();
            for (int i = 0; i < 5 && !knocked; i++)
            {
                if (ra != null && !ra.IsChambered) ra.CycleAction();
                AimClear(rifle, aim, pop.transform);
                PullTrigger(rifle.GetComponent<XRBaseInteractable>());
                yield return 0.3f;
            }
            T.Check(knocked, "bắn trúng bia bật: bia đổ, được tính điểm");
        }

        GrenadeTargetZone zone = Object.FindAnyObjectByType<GrenadeTargetZone>(FindObjectsInactive.Include);
        if (T.Check(zone != null, "phòng 4 có vùng mục tiêu ném lựu đạn"))
        {
            zone.ResetZone();
            T.Check(zone.Contains(zone.transform.position) && !zone.Contains(zone.transform.position + Vector3.right * (zone.radius + 1f)),
                $"vùng ném nhận điểm nổ trong bán kính {zone.radius:0.#} m, bỏ qua điểm ngoài vùng");
            zone.MarkDone();
            T.Check(zone.IsDone, "nổ trúng vùng: đánh dấu hoàn thành");
        }
    }
}
