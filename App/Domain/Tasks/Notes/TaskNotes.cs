namespace App.Domain.Tasks.Notes;

public sealed record TaskNotes(IReadOnlyList<NoteTask> Tasks, IReadOnlyList<NoteError> Errors)
{
    public bool IsCreatable => Tasks.Count > 0 && Errors.Count == 0;


    public object ToOutput() =>
        new
        {
            tasks = TaskOutputs(),
            errors = ErrorOutputs(),
        };


    public object ToRefusal() =>
        new
        {
            error = "Invalid notes",
            tasks = TaskOutputs(),
            errors = ErrorOutputs(),
        };


    IEnumerable<object> TaskOutputs() =>
        Tasks.Select(task => new
        {
            line = task.Line,
            title = task.Title,
            description = task.Description,
        });


    IEnumerable<object> ErrorOutputs() =>
        Errors.Select(error => new
        {
            line = error.Line,
            error = error.Error,
        });
}
