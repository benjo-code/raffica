using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

/// <summary>Why a plan cannot be made, with what stands in the way if that is it. The default value says that it can.</summary>
internal readonly record struct Reason
{
    private Reason(EditRefusal refusal, MoveObstacle obstacle) => (Refusal, Obstacle) = (refusal, obstacle);

    public EditRefusal Refusal { get; }

    /// <summary>Never <see cref="MoveObstacle.None"/> with <see cref="EditRefusal.CannotMove"/>, and always with every other refusal.</summary>
    public MoveObstacle Obstacle { get; }

    public bool IsRefused => Refusal != EditRefusal.None;

    public static implicit operator Reason(EditRefusal refusal) => new(refusal, refusal == EditRefusal.CannotMove ? MoveObstacle.Other : MoveObstacle.None);

    public static implicit operator Reason(MoveObstacle obstacle) => new(obstacle == MoveObstacle.None ? EditRefusal.None : EditRefusal.CannotMove, obstacle);
}
