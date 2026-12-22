using App.Domain.Agenda;
using App.Models;
using Cube.Data;
using Cube.Data.Models;
using Cube.Web.OpenApi.Attributes;

namespace App.Resources;

[NullableKeys("link", "color", "recurrence", "recurrence.until", "occurrence")]
public sealed class AgendaItemResource(UserResource users, DateTimeConfiguration dates) : ModelResource<AgendaItem>
{
    public override object ToOutput(AgendaItem item) =>
        new
        {
            id = item.Id,
            workspace = item.Workspace,
            title = item.Title,
            description = item.Description,
            starts_at = item.StartsAt,
            ends_at = item.EndsAt,
            all_day = item.AllDay,
            link = item.Link,
            color = item.Color,
            recurrence = Recurrence.Of(item)?.ToOutput(),
            // A recurring item is listed once per occurrence, with its dates: this day names it in a change
            occurrence = item.IsRecurring
                ? DateOnly.FromDateTime(dates.ToApplicationTime(item.StartsAt).DateTime).ToString("yyyy-MM-dd")
                : null,
            participants = item.Series.Participants.IsLoaded
                ? users.Of(item.ParticipantUsers)
                : users.Of(Array.Empty<User>()),
            created_by = item.CreatedBy,
        };
}
