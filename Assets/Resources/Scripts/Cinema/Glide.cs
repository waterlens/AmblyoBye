using UnityEngine;

namespace AmblyoBye.Cinema
{
    // Critically damped motion. It starts and ends softly, does not overshoot from rest, gives the same path at any frame rate
    // and takes a new target at any time without a jolt, so a dragged slider moves the screen as smoothly as a single click.
    internal static class Glide
    {
        // 99 % of the way is done after this time.
        public const float Seconds = 0.35f;

        private const float Rate = 6.64f / Seconds;

        // Metres, radians and shares of the size: far below one display pixel.
        private const float Precision = 0.0002f;

        public static void Step(ref float value, ref float velocity, float target, float deltaTime)
        {
            float decay = Mathf.Exp(-Rate * deltaTime);
            float offset = value - target;
            float drift = (velocity + Rate * offset) * deltaTime;
            velocity = (velocity - Rate * drift) * decay;
            value = target + (offset + drift) * decay;
        }

        public static void Step(ref Vector3 value, ref Vector3 velocity, Vector3 target, float deltaTime)
        {
            float decay = Mathf.Exp(-Rate * deltaTime);
            Vector3 offset = value - target;
            Vector3 drift = (velocity + offset * Rate) * deltaTime;
            velocity = (velocity - drift * Rate) * decay;
            value = target + (offset + drift) * decay;
        }

        public static bool HasArrived(float value, float velocity, float target)
        {
            return Mathf.Abs(value - target) < Precision && Mathf.Abs(velocity) < Precision * Rate;
        }

        public static bool HasArrived(Vector3 value, Vector3 velocity, Vector3 target)
        {
            const float PrecisionSqr = Precision * Precision;
            return (value - target).sqrMagnitude < PrecisionSqr && velocity.sqrMagnitude < PrecisionSqr * Rate * Rate;
        }
    }

    internal struct GlidingFloat
    {
        public float Value;
        public float Target;

        private float _velocity;

        public void Jump(float value)
        {
            Value = value;
            Target = value;
            _velocity = 0f;
        }

        // Returns false once the target is reached.
        public bool Step(float deltaTime)
        {
            Glide.Step(ref Value, ref _velocity, Target, deltaTime);
            if (!Glide.HasArrived(Value, _velocity, Target))
            {
                return true;
            }

            Jump(Target);
            return false;
        }
    }

    // Directions glide along their chord and are normalized where they are used; seen from the viewpoint that is an arc.
    internal struct GlidingStance
    {
        public Stance Value;
        public Stance Target;

        private Stance _velocity;

        public void Jump(in Stance stance)
        {
            Value = stance;
            Target = stance;
            _velocity = default;
        }

        // Puts the surface somewhere else at once. The way it is turned, and what it is turning to, stays.
        public void Carry(Vector3 direction, float distance)
        {
            Value.Direction = direction;
            Value.Distance = distance;
            Target.Direction = direction;
            Target.Distance = distance;
            _velocity = default;
        }

        // Describes the same places from another viewpoint.
        public void ShiftViewpoint(Vector3 shift)
        {
            ShiftViewpoint(ref Value, shift);
            ShiftViewpoint(ref Target, shift);
        }

        // Returns false once the target is reached.
        public bool Step(float deltaTime)
        {
            Glide.Step(ref Value.Direction, ref _velocity.Direction, Target.Direction, deltaTime);
            Glide.Step(ref Value.Distance, ref _velocity.Distance, Target.Distance, deltaTime);
            Glide.Step(ref Value.Forward, ref _velocity.Forward, Target.Forward, deltaTime);
            Glide.Step(ref Value.Up, ref _velocity.Up, Target.Up, deltaTime);

            if (!Glide.HasArrived(Value.Direction, _velocity.Direction, Target.Direction)
                || !Glide.HasArrived(Value.Distance, _velocity.Distance, Target.Distance)
                || !Glide.HasArrived(Value.Forward, _velocity.Forward, Target.Forward)
                || !Glide.HasArrived(Value.Up, _velocity.Up, Target.Up))
            {
                return true;
            }

            Jump(Target);
            return false;
        }

        private static void ShiftViewpoint(ref Stance stance, Vector3 shift)
        {
            Vector3 line = stance.Direction.normalized * stance.Distance - shift;
            stance.Direction = line.normalized;
            stance.Distance = line.magnitude;
        }
    }
}
