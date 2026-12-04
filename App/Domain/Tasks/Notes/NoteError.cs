namespace App.Domain.Tasks.Notes;

public sealed record NoteError(int Line, string Error)
{
    public const string TitleTooLong = "title_too_long";
    public const string DescriptionTooLong = "description_too_long";
    public const string DescriptionWithoutTask = "description_without_task";
    public const string TooManyTasks = "too_many_tasks";
}
