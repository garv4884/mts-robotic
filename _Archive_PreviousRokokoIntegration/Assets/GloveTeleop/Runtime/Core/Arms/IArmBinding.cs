namespace GloveTeleop
{
    public enum ArmKind
    {
        Instrument = 0,
        Camera = 1,
    }

    // what the engine needs from an arm in the scene. the unity side implements this for steve,
    // tests implement it with plain chains.
    public interface IArmBinding
    {
        string Id { get; }
        string DisplayName { get; }
        ArmKind Kind { get; }
        KinematicChain Chain { get; }
        bool IsAlive { get; }
        RigidPose BasePose { get; }
        void ReadJointValues(double[] q);
        void WriteJointValues(double[] q);
        bool HasJaw { get; }
        double ReadJaw();
        void WriteJaw(double value);
        void BeginControl();
        void EndControl();
    }

    public interface IViewSource
    {
        bool IsValid { get; }
        Quat ViewRotation { get; }
    }

    public sealed class FixedViewSource : IViewSource
    {
        public Quat rotation;

        public FixedViewSource(Quat rotation)
        {
            this.rotation = rotation;
        }

        public bool IsValid => true;
        public Quat ViewRotation => rotation;
    }
}
