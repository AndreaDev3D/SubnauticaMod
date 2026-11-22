using UnityEngine;

namespace AD3D_VehicleSolution.Runtime
{
    // A model part turned about its own pivot, by a rotation given in the vehicle's space. The model's import axes
    // are never used: the rest pose is taken relative to the vehicle once, and every rotation is about the vehicle's
    // own right / up / forward axes.
    public class Swing
    {
        public readonly Transform Part;
        private readonly Transform _body;
        private readonly Quaternion _restRel;

        public Swing(Transform body, Transform part)
        {
            _body = body;
            Part = part;
            _restRel = Quaternion.Inverse(body.rotation) * part.rotation;
        }

        public void Set(Quaternion bodyDelta) => Part.rotation = _body.rotation * bodyDelta * _restRel;
    }

    // A hinged part (hatch, lid) whose pivot sits on its hinge. Of the vehicle's three axes, either sense, it opens
    // about the one that carries the part's middle furthest up and out, so the hinge direction is found from the
    // model's shape rather than from its axes.
    public class Hinge
    {
        public readonly string Choice;
        private readonly Swing _swing;
        private readonly Vector3 _axis;
        private readonly float _angle;
        private float _t;
        private bool _settled = true;

        private Hinge(Swing swing, Vector3 axis, float angle, string choice)
        {
            _swing = swing;
            _axis = axis;
            _angle = angle;
            Choice = choice;
        }

        // upWeight / outWeight: how much rising and moving away from hullCentre (vehicle space) count
        public static Hinge Make(Transform body, Transform part, float angle, float upWeight, float outWeight, Vector3 hullCentre)
        {
            var pivot = body.InverseTransformPoint(part.position);
            var centre = Geometry.MeshBounds(part, body, out var b) ? b.center : pivot;
            var arm = centre - pivot;
            var axes = new[] { Vector3.right, Vector3.up, Vector3.forward };
            var names = new[] { "right", "up", "forward" };

            if (arm.magnitude < 0.01f)
                return new Hinge(new Swing(body, part), Vector3.right, angle,
                    $"pivot at the part's middle (no hinge offset): guessed the vehicle's right axis, +{angle}");

            var best = float.MinValue;
            var bestAxis = Vector3.right;
            var bestAngle = angle;
            var choice = "";
            for (var i = 0; i < 3; i++)
            {
                foreach (var sign in new[] { 1f, -1f })
                {
                    var swung = pivot + Quaternion.AngleAxis(sign * angle, axes[i]) * arm;
                    var up = swung.y - centre.y;
                    var outward = (swung - hullCentre).magnitude - (centre - hullCentre).magnitude;
                    var score = upWeight * up + outWeight * outward;
                    if (score > best)
                    {
                        best = score;
                        bestAxis = axes[i];
                        bestAngle = sign * angle;
                        choice = $"about the vehicle's {names[i]} axis, {bestAngle:+0;-0} deg (middle rises {up:0.00} m, moves out {outward:0.00} m)";
                    }
                }
            }
            return new Hinge(new Swing(body, part), bestAxis, bestAngle, choice);
        }

        public void Update(bool open, float rate)
        {
            var target = open ? 1f : 0f;
            if (_settled && Mathf.Approximately(_t, target))
                return;
            _t = Mathf.Lerp(_t, target, 1f - Mathf.Exp(-rate * Time.deltaTime));
            if (Mathf.Abs(_t - target) < 0.001f)
                _t = target;
            _settled = Mathf.Approximately(_t, target);
            _swing.Set(Quaternion.AngleAxis(_angle * _t, _axis));
        }
    }
}
