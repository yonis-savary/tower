#:package Microsoft.CodeAnalysis.CSharp@5.0.0

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

const int MinimumBrokenCalls = 3;

var files = args
    .SelectMany(folder => Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
    .Where(IsHandWritten);

foreach (var file in files)
{
    var source = SourceText.From(File.ReadAllText(file));
    var root = CSharpSyntaxTree.ParseText(source).GetRoot();
    var changes = ChainBreaks(root, source)
        .Concat(AttributeBreaks(root, source))
        .Concat(AttributeValueJoins(root))
        .Concat(TrailingCommas(root, source))
        .OrderBy(change => change.Span.Start)
        .ToList();
    if (changes.Count == 0)
        continue;

    File.WriteAllText(file, source.WithChanges(changes).ToString());
}


static bool IsHandWritten(string file) =>
    !file.EndsWith(".g.cs") && !file.Split(Path.DirectorySeparatorChar).Any(folder => folder is "bin" or "obj");


static IEnumerable<TextChange> ChainBreaks(SyntaxNode root, SourceText source) =>
    root.DescendantNodes()
        .OfType<ExpressionSyntax>()
        .Where(node => IsChainTop(node) && !node.Ancestors().OfType<InterpolationSyntax>().Any())
        .Select(CallStarts)
        .Where(calls => calls.Count >= MinimumBrokenCalls)
        .SelectMany(calls => calls
            .Skip(1)
            .Where(start => !StartsLine(start))
            .Select(start => new TextChange(new TextSpan(start.SpanStart, 0), $"\n{IndentationOf(source, calls[0])}    ")));


// Only the attributes that set properties: rows of values such as [InlineData(1, 2)] stay on one line
static IEnumerable<TextChange> AttributeBreaks(SyntaxNode root, SourceText source) =>
    root.DescendantNodes()
        .OfType<AttributeArgumentListSyntax>()
        .Where(list => list.Arguments.Count >= 2 && list.Arguments.Any(argument => argument.NameEquals is not null))
        .SelectMany(list => list.Arguments
            .Select(argument => argument.GetFirstToken())
            .Where(start => !StartsLine(start))
            .Select(start => new TextChange(new TextSpan(start.SpanStart, 0), $"\n{IndentationOf(source, list.OpenParenToken)}    ")));


static IEnumerable<TextChange> AttributeValueJoins(SyntaxNode root) =>
    root.DescendantNodes()
        .OfType<NameEqualsSyntax>()
        .Where(name => name.Parent is AttributeArgumentSyntax)
        .Select(name => (Equal: name.EqualsToken, Value: name.EqualsToken.GetNextToken()))
        .Where(pair => StartsLine(pair.Value) && HasOnlyWhitespace(pair.Equal.TrailingTrivia.Concat(pair.Value.LeadingTrivia)))
        .Select(pair => new TextChange(TextSpan.FromBounds(pair.Equal.Span.End, pair.Value.SpanStart), " "));


static bool HasOnlyWhitespace(IEnumerable<SyntaxTrivia> trivia) =>
    trivia.All(piece => piece.IsKind(SyntaxKind.WhitespaceTrivia) || piece.IsKind(SyntaxKind.EndOfLineTrivia));


static string IndentationOf(SourceText source, SyntaxToken token)
{
    var line = source.Lines.GetLineFromPosition(token.SpanStart).ToString();

    return line[..^line.TrimStart().Length];
}


static IEnumerable<TextChange> TrailingCommas(SyntaxNode root, SourceText source)
{
    foreach (var node in root.DescendantNodes())
    {
        var (last, separators, count, close) = node switch
        {
            InitializerExpressionSyntax list => (list.Expressions.LastOrDefault() as SyntaxNode, list.Expressions.SeparatorCount, list.Expressions.Count, list.CloseBraceToken),
            AnonymousObjectCreationExpressionSyntax list => (list.Initializers.LastOrDefault(), list.Initializers.SeparatorCount, list.Initializers.Count, list.CloseBraceToken),
            _ => default,
        };
        if (last is null || separators == count || LineOf(source, last.Span.End) == LineOf(source, close.SpanStart))
            continue;

        yield return new TextChange(new TextSpan(last.Span.End, 0), ",");
    }
}


static int LineOf(SourceText source, int position) => source.Lines.GetLineFromPosition(position).LineNumber;


static bool StartsLine(SyntaxToken token) =>
    token.GetPreviousToken().TrailingTrivia.Concat(token.LeadingTrivia).Any(trivia => trivia.IsKind(SyntaxKind.EndOfLineTrivia));


static bool IsChainTop(ExpressionSyntax node) =>
    Receiver(node) is not null && !(node.Parent is ExpressionSyntax parent && (Receiver(parent) == node || IsAfterNullCheck(node)));


static bool IsAfterNullCheck(ExpressionSyntax node) =>
    node.Parent is ConditionalAccessExpressionSyntax access && access.WhenNotNull == node;


static ExpressionSyntax? Receiver(ExpressionSyntax node) => node switch
{
    InvocationExpressionSyntax call => call.Expression,
    MemberAccessExpressionSyntax member => member.Expression,
    ElementAccessExpressionSyntax element => element.Expression,
    PostfixUnaryExpressionSyntax suffix => suffix.Operand,
    ConditionalAccessExpressionSyntax access => access.Expression,
    _ => null,
};


// One token per call, in source order: where the call starts, with the properties read just before it
static List<SyntaxToken> CallStarts(ExpressionSyntax top)
{
    var calls = new List<SyntaxToken>();
    SyntaxToken? start = null;
    Walk(top);

    return calls;

    void Walk(ExpressionSyntax node)
    {
        if (node is ConditionalAccessExpressionSyntax access)
        {
            Walk(access.Expression);
            start ??= access.OperatorToken;
            Walk(access.WhenNotNull);
            return;
        }

        if (Receiver(node) is { } receiver)
            Walk(receiver);

        if (node is MemberAccessExpressionSyntax member)
            start ??= member.OperatorToken;
        if (node is not InvocationExpressionSyntax)
            return;

        calls.Add(start ?? node.GetFirstToken());
        start = null;
    }
}
