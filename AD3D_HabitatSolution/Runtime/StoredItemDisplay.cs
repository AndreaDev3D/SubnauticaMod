using System.Collections.Generic;
using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // Shows what a storage holds, on marked spots of the model: the first stored item on the first spot, and so on.
    // What is shown is a look-only copy of the stored item itself, so it is the game's own model for whatever is in
    // that slot, and an empty slot shows nothing. The copies are rebuilt only when the storage changes.
    public class StoredItemDisplay
    {
        private readonly ItemsContainer _container;
        private readonly Transform[] _spots;
        private readonly Transform _upright;
        private readonly List<GameObject> _shown = new List<GameObject>();
        private bool _dirty = true;

        // 0: items are shown at their own size. Otherwise nothing is shown bigger than this share of the distance
        // between the two closest spots (a melon in a drawer made for six crops).
        public float MaxSizeOfSpacing;

        // upright: the piece itself. A spot only gives the place; the model's markers keep their import axes, so the
        // item stands the way the piece stands, not the way the marker is turned.
        public StoredItemDisplay(ItemsContainer container, Transform[] spots, Transform upright)
        {
            _container = container;
            _spots = spots;
            _upright = upright;
            _container.onAddItem += Changed;
            _container.onRemoveItem += Changed;
        }

        private void Changed(InventoryItem item) => _dirty = true;

        public void Release()
        {
            _container.onAddItem -= Changed;
            _container.onRemoveItem -= Changed;
            Clear();
        }

        private void Clear()
        {
            foreach (var copy in _shown)
                if (copy != null)
                    Object.Destroy(copy);
            _shown.Clear();
        }

        public void Refresh()
        {
            if (!_dirty)
                return;
            _dirty = false;
            Clear();
            var maxSize = 0f;
            if (MaxSizeOfSpacing > 0f && _spots.Length > 1)
            {
                var nearest = float.MaxValue;
                for (var a = 0; a < _spots.Length; a++)
                    for (var b = a + 1; b < _spots.Length; b++)
                        nearest = Mathf.Min(nearest, Vector3.Distance(_spots[a].position, _spots[b].position));
                maxSize = nearest * MaxSizeOfSpacing;
            }
            var i = 0;
            foreach (InventoryItem item in _container)
            {
                if (i >= _spots.Length)
                    break;
                if (item == null || item.item == null)
                    continue;
                var copy = LookOnlyCopy(item.item.gameObject, _spots[i], _upright, maxSize);
                if (copy != null)
                    _shown.Add(copy);
                i++;
            }
        }

        // A copy of an item (or of an item's prefab) that keeps only what is seen: meshes, renderers and the sky
        // lighting. Standing on the spot: its lowest point sits at the spot's origin.
        // maxSize: 0, or the biggest the copy may be in any direction (it is scaled down to it).
        public static GameObject LookOnlyCopy(GameObject source, Transform spot, Transform upright, float maxSize = 0f)
        {
            if (source == null || spot == null || upright == null)
                return null;
            var wasActive = source.activeSelf;
            var copy = Object.Instantiate(source, spot, false);   // a stored item is inactive, so nothing on the copy wakes up
            copy.SetActive(false);
            copy.name = "Shown_" + source.name;

            // behaviours first, then shapes, then bodies: a component cannot go while another still needs it
            foreach (var behaviour in copy.GetComponentsInChildren<MonoBehaviour>(true))
                if (behaviour != null && !(behaviour is SkyApplier))
                    Object.DestroyImmediate(behaviour);
            foreach (var collider in copy.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(collider);
            foreach (var body in copy.GetComponentsInChildren<Rigidbody>(true))
                Object.DestroyImmediate(body);
            foreach (var animator in copy.GetComponentsInChildren<Animator>(true))
                animator.enabled = false;

            copy.transform.localPosition = Vector3.zero;
            copy.transform.rotation = upright.rotation;
            foreach (var child in copy.GetComponentsInChildren<Transform>(true))
                child.gameObject.layer = spot.gameObject.layer;
            copy.SetActive(true);

            // stand it on the spot
            var renderers = copy.GetComponentsInChildren<Renderer>();
            if (renderers.Length > 0)
            {
                var bounds = Around(renderers);
                var biggest = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
                if (maxSize > 0f && biggest > maxSize)
                {
                    copy.transform.localScale *= maxSize / biggest;
                    bounds = Around(renderers);
                }
                var up = upright.up;
                var lift = Vector3.Dot(spot.position - bounds.center, up) + Vector3.Dot(bounds.extents, Abs(up));
                copy.transform.position += up * lift;
            }
            return copy;
        }

        private static Bounds Around(Renderer[] renderers)
        {
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers)
                bounds.Encapsulate(renderer.bounds);
            return bounds;
        }

        private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
    }
}
