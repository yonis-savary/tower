namespace App.Models;

public partial class DocPageVersion
{
    public IReadOnlyList<string> TagList => DocPage.Strings(Tags);
}
