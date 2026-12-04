using App.Models;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("title", "body")]
public sealed class NotificationRuleResource : ModelResource<NotificationRule>
{
    public override object ToOutput(NotificationRule rule) => new
    {
        id = rule.Id,
        name = rule.Name,
        listen = rule.ListenPatterns,
        title = rule.Title,
        body = rule.Body,
        enabled = rule.Enabled,
        created_at = rule.CreatedAt,
    };
}
