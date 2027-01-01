using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing;

/// <summary>Why a plan cannot be made, with what stands in the way if that is it. The default value says that it can.</summary>
internal readonly record struct Reason
{
    private Reason(EditRefusal refusal, MoveObstacle obstacle, SheetNameProblem nameProblem = SheetNameProblem.None) => (Refusal, Obstacle, NameProblem) = (refusal, obstacle, nameProblem);

    public EditRefusal Refusal { get; }

    /// <summary>Never <see cref="MoveObstacle.None"/> with <see cref="EditRefusal.CannotMove"/> and <see cref="EditRefusal.CannotChangeSheet"/>, and always with every other refusal.</summary>
    public MoveObstacle Obstacle { get; }

    /// <summary>Never <see cref="SheetNameProblem.None"/> with <see cref="EditRefusal.SheetName"/>, and always with every other refusal.</summary>
    public SheetNameProblem NameProblem { get; }

    public bool IsRefused => Refusal != EditRefusal.None;

    public static implicit operator Reason(EditRefusal refusal) =>
        new(refusal, refusal is EditRefusal.CannotMove or EditRefusal.CannotChangeSheet ? MoveObstacle.Other : MoveObstacle.None);

    public static implicit operator Reason(SheetNameProblem problem) => new(problem == SheetNameProblem.None ? EditRefusal.None : EditRefusal.SheetName, MoveObstacle.None, problem);

    public static implicit operator Reason(MoveObstacle obstacle) => new(obstacle == MoveObstacle.None ? EditRefusal.None : EditRefusal.CannotMove, obstacle);

    /// <summary>What cannot follow a sheet that gets another name or is deleted.</summary>
    public static Reason OfSheet(MoveObstacle obstacle) => new(obstacle == MoveObstacle.None ? EditRefusal.None : EditRefusal.CannotChangeSheet, obstacle);
}
