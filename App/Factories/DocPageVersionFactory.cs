using App.Models;
using Cube.Data.Models;
using Faker = Bogus.Faker;

namespace App.Factories;

// Tags as a list: the OpenAPI document reads the shape of a page from one of these
public sealed class DocPageVersionFactory : ModelFactory<DocPageVersion>
{
    protected override IReadOnlyDictionary<string, object?> Definition(Faker faker) =>
        new Dictionary<string, object?>
        {
            ["title"] = faker.Lorem.Sentence(3),
            ["content"] = $"# {faker.Lorem.Sentence(3)}\n\n{faker.Lorem.Paragraph()}",
            ["tags"] = faker.Lorem.Words(2)
                .Cast<object?>()
                .ToList(),
        };
}
