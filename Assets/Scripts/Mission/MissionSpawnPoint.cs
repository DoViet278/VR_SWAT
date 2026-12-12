using System;
using UnityEngine;
using UnityEngine.AI;

namespace VRSwat.Mission
{
    public enum SpawnGroup { Enemy, Hostage }

    public sealed class MissionSpawnPoint : MonoBehaviour
    {
        [SerializeField] SpawnGroup group;
        [SerializeField] GameObject[] patrolRoute = Array.Empty<GameObject>();

        public SpawnGroup Group => group;
        public GameObject[] PatrolRoute => patrolRoute;

        public bool TryGetPosition(out Vector3 position)
        {
            var origin = transform.position;
            bool found = NavMesh.SamplePosition(origin, out var hit, 0.6f, NavMesh.AllAreas);
            position = hit.position;
            return found && Mathf.Abs(position.y - origin.y) <= 0.35f;
        }

        void OnDrawGizmos()
        {
            Gizmos.color = group == SpawnGroup.Enemy ? Color.red : Color.cyan;
            Gizmos.DrawWireSphere(transform.position, 0.16f);
            Gizmos.DrawRay(transform.position, transform.forward * 0.45f);
        }
    }
}
