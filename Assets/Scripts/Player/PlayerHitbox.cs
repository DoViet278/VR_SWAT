using UnityEngine;

namespace VRSwat.Player
{
    /// <summary>
    /// Một vùng trúng đạn của người chơi (đầu / thân / tay chân). Gắn cùng GameObject với collider,
    /// nhận sát thương rồi quy về <see cref="PlayerHealth"/> ở object cha, có nhân thêm hệ số riêng
    /// (vd. đầu 2x, tay chân 0.6x).
    ///
    /// Vì sao cần: Gun và VRGrenade tìm sát thương bằng GetComponentInParent&lt;IDamageable&gt;() từ
    /// collider trúng đạn, nên component này ở gần collider hơn sẽ được tìm thấy trước PlayerHealth
    /// và quyết định được hệ số theo bộ phận. Không gắn hitbox thì sát thương vẫn tới PlayerHealth
    /// bình thường (hệ số 1), nên đây là phần tùy chọn.
    ///
    /// KHUNG: chưa gắn vào prefab người chơi, chỉ cần thêm collider con (Head / Chest...) rồi gắn
    /// script này khi muốn phân biệt chỗ trúng.
    /// </summary>
    [DisallowMultipleComponent]
    public class PlayerHitbox : MonoBehaviour, IDamageable
    {
        [Tooltip("Để trống sẽ tự tìm PlayerHealth trên object cha.")]
        [SerializeField] private PlayerHealth _health;

        [Tooltip("Hệ số nhân sát thương của bộ phận này: đầu 2, thân 1, tay chân 0.6...")]
        [SerializeField, Min(0f)] private float _damageMultiplier = 1f;

        [Tooltip("Tên bộ phận, chỉ để debug / log (Head, Chest, LeftArm...).")]
        [SerializeField] private string _partName = "Body";

        /// <summary>Hệ số nhân sát thương của bộ phận này.</summary>
        public float DamageMultiplier => _damageMultiplier;

        /// <summary>Tên bộ phận (debug).</summary>
        public string PartName => _partName;

        /// <summary>PlayerHealth mà hitbox này quy về.</summary>
        public PlayerHealth Health => _health;

        private void Awake()
        {
            if (_health == null) _health = GetComponentInParent<PlayerHealth>();
            if (_health == null)
                Debug.LogWarning($"{name}: PlayerHitbox không tìm thấy PlayerHealth ở object cha, " +
                                 "sát thương vào bộ phận này sẽ bị bỏ qua.", this);
        }

        /// <summary>Súng / lựu đạn (IDamageable). Nhân hệ số bộ phận rồi chuyển cho PlayerHealth.</summary>
        void IDamageable.ApplyDamage(float damage, RaycastHit hit)
        {
            if (_health == null) return;
            Vector3? from = hit.point != Vector3.zero ? hit.point + hit.normal : (Vector3?)null;
            _health.ApplyDamage(damage, from, _damageMultiplier);
        }

        /// <summary>Cho SendMessage("TakeDamage", float) nếu có script bắn trực tiếp vào hitbox.</summary>
        public void TakeDamage(float amount)
        {
            if (_health == null) return;
            _health.ApplyDamage(amount, null, _damageMultiplier);
        }
    }
}
