using PhotoDeepView.Core.Faces;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Tests;

/// <summary>2.3 : auto-complétion des noms de personnes.</summary>
public class NameSuggesterTests
{
    private static readonly Person[] Persons =
    [
        new(1, "Élodie Martin", 3, 3),
        new(2, "Marc Eliot", 40, 30),
        new(3, "Eloïse Dubois", 12, 10),
        new(4, "Paul Renaud", 80, 60),
        new(5, "Jean-Luc Ellis", 1, 1),
    ];

    [Fact]
    public void Typed_letters_match_the_start_of_the_name_or_of_a_word_ignoring_accents_and_case()
    {
        Assert.Equal(["Marc Eliot", "Eloïse Dubois", "Élodie Martin", "Jean-Luc Ellis"], NameSuggester.Suggest(Persons, "el").Select(p => p.Name));
        Assert.Equal(["Élodie Martin"], NameSuggester.Suggest(Persons, "ÉLOD").Select(p => p.Name));
        Assert.Equal(["Jean-Luc Ellis"], NameSuggester.Suggest(Persons, "luc").Select(p => p.Name)); // après un trait d'union
        Assert.Empty(NameSuggester.Suggest(Persons, "lodie")); // pas au milieu d'un mot
    }

    [Fact]
    public void The_most_often_named_people_come_first()
    {
        Assert.Equal(["Paul Renaud", "Marc Eliot", "Eloïse Dubois"], NameSuggester.Suggest(Persons, "", max: 3).Select(p => p.Name));
    }

    [Fact]
    public void A_name_typed_with_other_accents_or_case_joins_the_existing_person()
    {
        Assert.Equal(1, NameSuggester.Existing(Persons, "  elodie MARTIN ")!.Id);
        Assert.Null(NameSuggester.Existing(Persons, "Elodie"));

        // La base fait le même rapprochement : pas de doublon.
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var id = db.GetOrCreatePerson("Élodie Martin");
        Assert.Equal(id, db.GetOrCreatePerson("elodie martin"));
    }
}
