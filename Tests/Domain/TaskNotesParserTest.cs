using App.Domain.Tasks.Notes;

namespace Tests.Domain;

public sealed class TaskNotesParserTest
{
    static TaskNotes Parse(string text) => new TaskNotesParser().Parse(text);


    [Fact]
    public void LinesWithoutIndentationAreTitlesAndIndentedLinesTheirDescription()
    {
        var notes = Parse(
            "Refonte du bandeau\n\tBouton visible sur mobile\n\t- vérifier le wording\n\t\t- avec le content\nCorriger la synchro\nPréparer la démo");

        Assert.Equal(
            [
                new NoteTask(
                    1,
                    "Refonte du bandeau",
                    "Bouton visible sur mobile\n- vérifier le wording\n\t- avec le content"),
                new NoteTask(5, "Corriger la synchro", ""),
                new NoteTask(6, "Préparer la démo", ""),
            ],
            notes.Tasks);
        Assert.Empty(notes.Errors);
    }


    [Fact]
    public void SpacesIndentLikeTabsAndOnlyTheCommonIndentationIsRemoved()
    {
        var notes = Parse("Collé depuis ailleurs\n    premier point\n      détail\n    second point");

        Assert.Equal("premier point\n  détail\nsecond point", notes.Tasks[0].Description);
    }


    [Fact]
    public void CommentLinesAreIgnoredOnlyWithoutIndentation()
    {
        var notes = Parse(
            "// Décision : on attend le design\nTâche\n\t// gardé dans la description\n// ignoré\n\tsuite");

        Assert.Equal("// gardé dans la description\nsuite", Assert.Single(notes.Tasks).Description);
    }


    [Fact]
    public void BlankLinesAreKeptInsideADescriptionOnly()
    {
        var notes = Parse("\nTâche\n\n\tpremier paragraphe\n\n\tsecond paragraphe\n\nAutre tâche\n");

        Assert.Equal("premier paragraphe\n\nsecond paragraphe", notes.Tasks[0].Description);
        Assert.Equal("", notes.Tasks[1].Description);
    }


    [Fact]
    public void WindowsLineEndingsAreSupported()
    {
        var notes = Parse("Tâche\r\n\tdétail\r\nAutre");

        Assert.Equal(["Tâche", "Autre"], notes.Tasks.Select(task => task.Title));
        Assert.Equal("détail", notes.Tasks[0].Description);
    }


    [Fact]
    public void ADescriptionBeforeTheFirstTitleIsReportedOnce()
    {
        var notes = Parse("\tsans tâche\n\tencore\nTâche");

        Assert.Equal([new NoteError(1, NoteError.DescriptionWithoutTask)], notes.Errors);
        Assert.Equal(["Tâche"], notes.Tasks.Select(task => task.Title));
    }


    [Fact]
    public void TooLongTitlesAndDescriptionsAreReportedOnTheTitleLine()
    {
        var notes = Parse("Courte\n" + new string('t', 256) + "\nAvec description\n\t" + new string('d', 20001));

        Assert.Equal(
            [new NoteError(2, NoteError.TitleTooLong), new NoteError(3, NoteError.DescriptionTooLong)],
            notes.Errors);
    }


    [Fact]
    public void TheFiftyFirstTaskIsReported()
    {
        var notes = Parse(string.Join("\n", Enumerable.Range(1, 51).Select(index => $"Tâche {index}")));

        Assert.Equal(51, notes.Tasks.Count);
        Assert.Equal([new NoteError(51, NoteError.TooManyTasks)], notes.Errors);
    }


    [Fact]
    public void EmptyNotesHaveNoTaskAndCannotBeCreated()
    {
        var notes = Parse("\n// seulement une note\n");

        Assert.Empty(notes.Tasks);
        Assert.False(notes.IsCreatable);
    }
}
