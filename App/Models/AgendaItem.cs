namespace App.Models;

public partial class AgendaItem
{
    // The item an occurrence was read from: it holds the participants and the removed days
    AgendaItem? series;

    public bool IsRecurring => Recurrence is not null;

    public AgendaItem Series => series ?? this;

    // With `participants._user` loaded
    public IReadOnlyList<User> ParticipantUsers =>
    [
        .. Series.Participants.Values.Select(participant => participant.UserRelation.Value!)
    ];


    // A copy of the item with the dates (UTC) of one of its occurrences, never saved
    public AgendaItem Occurrence(DateTime startsAt, DateTime endsAt)
    {
        var occurrence = FromDictionary(Data);
        occurrence.series = Series;
        occurrence.StartsAt = startsAt;
        occurrence.EndsAt = endsAt;
        return occurrence;
    }
}
