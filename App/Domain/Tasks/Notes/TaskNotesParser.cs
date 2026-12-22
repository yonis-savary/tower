using System.Text.RegularExpressions;
using App.Requests.Tasks;

namespace App.Domain.Tasks.Notes;

public sealed partial class TaskNotesParser
{
    public const int MaxTasks = 50;

    const string NotePrefix = "//";

    // The characters PHP trim() removes
    static readonly char[] Blank = [' ', '\t', '\n', '\r', '\0', '\v'];

    sealed record Block(int Line, string Title, List<string> Body);


    public TaskNotes Parse(string text)
    {
        var blocks = new List<Block>();
        var errors = new List<NoteError>();
        var lines = LineBreak().Split(text);

        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            var lastBlock = blocks.LastOrDefault();

            if (line.Trim(Blank) == "")
            {
                lastBlock?.Body.Add("");
                continue;
            }

            if (IsIndented(line))
            {
                if (lastBlock is not null)
                    lastBlock.Body.Add(line);
                else if (errors.Count == 0)
                    errors.Add(new NoteError(index + 1, NoteError.DescriptionWithoutTask));
                continue;
            }

            if (line.StartsWith(NotePrefix, StringComparison.Ordinal))
                continue;

            blocks.Add(new Block(index + 1, line.Trim(Blank), []));
        }

        var tasks = blocks.Select(block => new NoteTask(block.Line, block.Title, Description(block.Body))).ToList();

        return new TaskNotes(tasks, [.. errors, .. LimitErrors(tasks)]);
    }


    static bool IsIndented(string line) => line.StartsWith(' ') || line.StartsWith('\t');


    static string Description(List<string> body)
    {
        var lines = WithoutSurroundingBlanks(body);
        var indentation = CommonIndentation(lines);

        return string.Join("\n", lines.Select(line => line == "" ? "" : line[indentation.Length..]));
    }


    static List<string> WithoutSurroundingBlanks(List<string> lines) =>
    [
        .. lines.SkipWhile(line => line == "")
            .Reverse()
            .SkipWhile(line => line == "")
            .Reverse()
    ];


    static string CommonIndentation(List<string> lines)
    {
        string? common = null;

        foreach (var line in lines)
        {
            if (line == "")
                continue;

            var indentation = Indentation().Match(line).Value;
            common = common is null ? indentation : SharedPrefix(common, indentation);
        }

        return common ?? "";
    }


    static string SharedPrefix(string first, string second)
    {
        var length = 0;
        while (length < Math.Min(first.Length, second.Length) && first[length] == second[length])
            length++;

        return first[..length];
    }


    static IEnumerable<NoteError> LimitErrors(List<NoteTask> tasks)
    {
        for (var position = 0; position < tasks.Count; position++)
        {
            var task = tasks[position];
            if (position == MaxTasks)
                yield return new NoteError(task.Line, NoteError.TooManyTasks);
            if (task.Title.Length > TaskContentRequest.MaxTitle)
                yield return new NoteError(task.Line, NoteError.TitleTooLong);
            if (task.Description.Length > TaskContentRequest.MaxDescription)
                yield return new NoteError(task.Line, NoteError.DescriptionTooLong);
        }
    }


    // What PCRE matches with \R
    [GeneratedRegex(@"\r\n|[\n\v\f\r\u0085\u2028\u2029]")]
    private static partial Regex LineBreak();


    [GeneratedRegex("^[ \t]*")]
    private static partial Regex Indentation();
}
