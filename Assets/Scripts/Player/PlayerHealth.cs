using UnityEngine;
using UnityEngine.Events;

namespace VRSwat.Player
{
    /// <summary>
    /// Máu của người chơi: giữ máu hiện tại, trừ máu khi bị bắn / nổ, hồi máu, và báo sự kiện khi chết.
    ///
    /// KHUNG (chưa nối với phần khác): script này chỉ quản lý con số máu và phát UnityEvent.
    /// Hiệu ứng màn hình đỏ, HUD, âm thanh, respawn, thua màn... gắn sau vào các event ở dưới
    /// (OnDamaged / OnHealthChanged / OnDied) hoặc gọi API công khai, không cần sửa file này.
    ///
    /// Gắn trên GameObject gốc của người chơi (XR Origin, object có tag "Player"):
    /// - Đạn / lựu đạn của NPC gửi sát thương bằng SendMessage("TakeDamage", float) (xem AttackAction,
    ///   NPCGrenade) nên component phải nằm ĐÚNG trên object NPC nhắm (object có tag Player), không ở con.
    /// - Súng của người chơi và VRGrenade tìm sát thương qua GetComponentInParent&lt;IDamageable&gt;()
    ///   nên các collider con (đầu / thân) chỉ cần gắn <see cref="PlayerHitbox"/> là tự quy về đây.
    ///
    /// Cách trừ máu: damage * HitboxMultiplier * DamageTakenScale, bỏ qua nếu đang bất tử hoặc còn
    /// trong thời gian miễn nhiễm sau phát trúng trước (HitCooldown).
    /// </summary>
    [DisallowMultipleComponent]
    public class PlayerHealth : MonoBehaviour, IDamageable
    {
        /// <summary>Người chơi trong scene (gán ở Awake). Để script khác khỏi phải FindWithTag("Player").</summary>
        public static PlayerHealth Current { get; private set; }

        [Header("Health")]
        [SerializeField, Min(1f)] private float _maxHealth = 100f;

        [Tooltip("Máu lúc bắt đầu màn. <= 0 hoặc lớn hơn MaxHealth thì lấy bằng MaxHealth.")]
        [SerializeField] private float _startHealth = -1f;

        [Header("Hồi máu")]
        [Tooltip("Máu hồi mỗi giây khi không trúng đạn trong RegenDelay giây. 0 = không tự hồi.")]
        [SerializeField, Min(0f)] private float _regenPerSecond;

        [Tooltip("Số giây kể từ phát trúng cuối mới bắt đầu hồi.")]
        [SerializeField, Min(0f)] private float _regenDelay = 5f;

        [Tooltip("Tự hồi tối đa tới ngần này máu (vd. 50 = chỉ hồi lại nửa thanh, mất thêm phải dùng " +
                 "MedKit). <= 0 = hồi tới full.")]
        [SerializeField] private float _regenCap = -1f;

        [Header("Nhận sát thương")]
        [Tooltip("Hệ số nhân sát thương nhận vào. 1 = bình thường, 0.5 = chỉ nhận nửa, 0 = bất tử.")]
        [SerializeField, Min(0f)] private float _damageTakenScale = 1f;

        [Tooltip("Bất tử (debug / cutscene). Vẫn phát OnDamageBlocked để biết là có bị bắn.")]
        [SerializeField] private bool _invulnerable;

        [Tooltip("Sau mỗi phát trúng, miễn nhiễm ngần này giây. 0 = tắt. Dùng để một loạt đạn hoặc một " +
                 "vụ nổ trúng nhiều collider không trừ máu nhiều lần.")]
        [SerializeField, Min(0f)] private float _hitCooldown;

        [Header("Events")]
        [Tooltip("Vừa bị trừ máu. Tham số = lượng máu thực tế đã mất.")]
        public UnityEvent<float> OnDamaged = new();

        [Tooltip("Bị bắn nhưng không mất máu (bất tử / đang miễn nhiễm). Tham số = lượng máu đã chặn.")]
        public UnityEvent<float> OnDamageBlocked = new();

        [Tooltip("Vừa được hồi máu. Tham số = lượng máu thực tế hồi được.")]
        public UnityEvent<float> OnHealed = new();

        [Tooltip("Máu thay đổi vì bất cứ lý do gì. Tham số = máu hiện tại (0..MaxHealth). Dùng cho HUD.")]
        public UnityEvent<float> OnHealthChanged = new();

        [Tooltip("Máu về 0.")]
        public UnityEvent OnDied = new();

        [Tooltip("Sống lại sau khi chết (Revive / ResetHealth).")]
        public UnityEvent OnRevived = new();

        private float _health;
        private float _lastHitTime = float.NegativeInfinity;
        private float _invulnerableUntil = float.NegativeInfinity;

        /// <summary>Máu hiện tại.</summary>
        public float Health => _health;

        /// <summary>Máu tối đa.</summary>
        public float MaxHealth => _maxHealth;

        /// <summary>Máu hiện tại theo tỉ lệ 0..1. Dùng cho thanh máu.</summary>
        public float HealthFraction => _maxHealth > 0f ? _health / _maxHealth : 0f;

        /// <summary>Đã chết (máu = 0).</summary>
        public bool IsDead { get; private set; }

        /// <summary>Bật / tắt bất tử lúc chạy (debug, cutscene, tutorial).</summary>
        public bool Invulnerable
        {
            get => _invulnerable;
            set => _invulnerable = value;
        }

        /// <summary>Thời điểm (Time.time) của phát trúng cuối. Dùng cho hiệu ứng / logic sau này.</summary>
        public float LastHitTime => _lastHitTime;

        /// <summary>
        /// Hướng (đã chuẩn hóa, phẳng theo mặt đất) từ người chơi tới chỗ phát bắn tới, để vẽ mũi chỉ
        /// hướng bị bắn. Vector3.zero nếu chưa biết hướng.
        /// </summary>
        public Vector3 LastHitFromDirection { get; private set; }

        private void Awake()
        {
            if (Current == null) Current = this;

            _health = _startHealth > 0f ? Mathf.Min(_startHealth, _maxHealth) : _maxHealth;
            IsDead = _health <= 0f;
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
        }

        private void Update()
        {
            RegenTick();
        }

        private void RegenTick()
        {
            if (IsDead || _regenPerSecond <= 0f) return;
            if (Time.time - _lastHitTime < _regenDelay) return;

            float cap = _regenCap > 0f ? Mathf.Min(_regenCap, _maxHealth) : _maxHealth;
            if (_health >= cap) return;

            float before = _health;
            _health = Mathf.Min(cap, _health + _regenPerSecond * Time.deltaTime);
            OnHealthChanged?.Invoke(_health);
            OnHealed?.Invoke(_health - before);
        }

        // ---------- Nhận sát thương ----------

        /// <summary>Đạn / dao của NPC gửi qua SendMessage("TakeDamage", float) khi không biết hướng bắn.</summary>
        public void TakeDamage(float amount) => ApplyDamage(amount, null, 1f);

        /// <summary>Trừ máu và biết chỗ phát bắn tới (để làm mũi chỉ hướng, rung tay bên bị bắn...).</summary>
        /// <remarks>Tên khác TakeDamage để SendMessage("TakeDamage") không bị nhầm overload (giống NPC).</remarks>
        public void TakeDamageFrom(float amount, Vector3 hitFrom) => ApplyDamage(amount, hitFrom, 1f);

        /// <summary>Súng / lựu đạn đi qua IDamageable (Gun, VRGrenade). Hướng lấy từ điểm trúng.</summary>
        void IDamageable.ApplyDamage(float damage, RaycastHit hit)
        {
            Vector3? from = hit.point != Vector3.zero ? hit.point + hit.normal : (Vector3?)null;
            ApplyDamage(damage, from, 1f);
        }

        /// <summary>
        /// Trừ máu qua một hitbox (đầu / thân / tay chân) có hệ số nhân riêng.
        /// <see cref="PlayerHitbox"/> gọi hàm này, code khác bình thường không cần.
        /// </summary>
        public void ApplyDamage(float damage, Vector3? hitFrom, float hitboxMultiplier)
        {
            if (IsDead) return;

            float amount = damage * Mathf.Max(0f, hitboxMultiplier);
            if (amount <= 0f) return;

            if (hitFrom.HasValue)
            {
                Vector3 dir = hitFrom.Value - transform.position;
                dir.y = 0f;
                if (dir.sqrMagnitude > 0.0001f) LastHitFromDirection = dir.normalized;
            }

            if (_invulnerable || _damageTakenScale <= 0f || Time.time < _invulnerableUntil)
            {
                OnDamageBlocked?.Invoke(amount);
                return;
            }

            amount *= _damageTakenScale;
            _health = Mathf.Max(0f, _health - amount);
            _lastHitTime = Time.time;
            if (_hitCooldown > 0f) _invulnerableUntil = Time.time + _hitCooldown;

            OnHealthChanged?.Invoke(_health);
            OnDamaged?.Invoke(amount);

            if (_health <= 0f) Die();
        }

        // ---------- Hồi máu / sống lại ----------

        /// <summary>Hồi máu (MedKit, đồng đội cứu). Đã chết thì không hồi, dùng <see cref="Revive"/>.</summary>
        /// <returns>Lượng máu thực tế hồi được.</returns>
        public float Heal(float amount)
        {
            if (IsDead || amount <= 0f) return 0f;

            float before = _health;
            _health = Mathf.Min(_maxHealth, _health + amount);
            float healed = _health - before;
            if (healed <= 0f) return 0f;

            OnHealthChanged?.Invoke(_health);
            OnHealed?.Invoke(healed);
            return healed;
        }

        /// <summary>Đổi máu tối đa lúc chạy (giáp, buff). Máu hiện tại được co lại cho vừa.</summary>
        public void SetMaxHealth(float maxHealth, bool healToFull = false)
        {
            _maxHealth = Mathf.Max(1f, maxHealth);
            _health = healToFull ? _maxHealth : Mathf.Min(_health, _maxHealth);
            OnHealthChanged?.Invoke(_health);
        }

        /// <summary>Sống lại với số máu cho trước (&lt;= 0 = full). Chỉ có tác dụng khi đang chết.</summary>
        public void Revive(float health = -1f)
        {
            if (!IsDead) return;

            _health = health > 0f ? Mathf.Min(health, _maxHealth) : _maxHealth;
            IsDead = false;
            _lastHitTime = float.NegativeInfinity;
            _invulnerableUntil = float.NegativeInfinity;
            LastHitFromDirection = Vector3.zero;

            OnHealthChanged?.Invoke(_health);
            OnRevived?.Invoke();
        }

        /// <summary>Về full máu (bắt đầu lại màn / tutorial). Đang chết thì sống lại luôn.</summary>
        public void ResetHealth()
        {
            if (IsDead)
            {
                Revive();
                return;
            }

            _health = _maxHealth;
            _lastHitTime = float.NegativeInfinity;
            _invulnerableUntil = float.NegativeInfinity;
            OnHealthChanged?.Invoke(_health);
        }

        /// <summary>Giết ngay, bỏ qua hệ số giảm sát thương và bất tử (hố tử thần, scripted event).</summary>
        public void Kill()
        {
            if (IsDead) return;

            _health = 0f;
            OnHealthChanged?.Invoke(_health);
            Die();
        }

        private void Die()
        {
            if (IsDead) return;

            IsDead = true;
            _health = 0f;
            OnDied?.Invoke();
        }

        // ---------- Debug trong Editor ----------

        [ContextMenu("Test: Take 25 Damage")]
        private void DebugDamage25() => TakeDamage(25f);

        [ContextMenu("Test: Heal 25")]
        private void DebugHeal25() => Heal(25f);

        [ContextMenu("Test: Full Health")]
        private void DebugResetHealth() => ResetHealth();

        private void OnValidate()
        {
            if (_startHealth > _maxHealth) _startHealth = _maxHealth;
            if (Application.isPlaying) _health = Mathf.Min(_health, _maxHealth);
        }
    }
}
