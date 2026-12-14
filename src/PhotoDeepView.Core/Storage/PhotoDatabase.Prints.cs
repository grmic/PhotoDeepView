using System.Globalization;
using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Sales;

namespace PhotoDeepView.Core.Storage;

/// <summary>Suivi des tirages et ventes (v1.9).</summary>
public sealed partial class PhotoDatabase
{
    private const string PrintColumns = "id, photo_id, kind, date, format, support, edition_no, edition_size, quantity, price, currency, client, place, note";

    /// <summary>Ajoute (Id = 0) ou modifie une ligne ; renvoie son identifiant.</summary>
    public long SavePrintRecord(PrintRecord record)
    {
        if (record.Quantity < 1) throw new ArgumentException(Localization.L.T("La quantité doit être d'au moins 1."));
        if (record.Price < 0) throw new ArgumentException(Localization.L.T("Le prix ne peut pas être négatif."));
        (string, object)[] values =
        [
            ("$photo", record.PhotoId), ("$kind", (int)record.Kind),
            ("$date", record.Date is { } d ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : DBNull.Value),
            ("$format", record.Format.Trim()), ("$support", record.Support.Trim()),
            ("$no", (object?)record.EditionNumber ?? DBNull.Value), ("$size", (object?)record.EditionSize ?? DBNull.Value),
            ("$qty", record.Quantity), ("$price", record.Price is { } p ? (double)p : DBNull.Value),
            ("$currency", record.Currency.Trim().ToUpperInvariant()), ("$client", record.Client.Trim()),
            ("$place", record.Place.Trim()), ("$note", record.Note.Trim()),
        ];
        if (record.Id == 0)
        {
            Execute("""
                INSERT INTO print_records (photo_id, kind, date, format, support, edition_no, edition_size, quantity, price, currency,
                    client, place, note, created_utc)
                VALUES ($photo, $kind, $date, $format, $support, $no, $size, $qty, $price, $currency, $client, $place, $note, $t);
                """, null, [.. values, ("$t", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture))]);
            return Convert.ToInt64(Scalar("SELECT last_insert_rowid();"), CultureInfo.InvariantCulture);
        }
        Execute("""
            UPDATE print_records SET kind = $kind, date = $date, format = $format, support = $support, edition_no = $no,
                edition_size = $size, quantity = $qty, price = $price, currency = $currency, client = $client, place = $place, note = $note
            WHERE id = $id AND photo_id = $photo;
            """, null, [.. values, ("$id", record.Id)]);
        return record.Id;
    }

    public void DeletePrintRecord(long id) => Execute("DELETE FROM print_records WHERE id = $id;", null, ("$id", id));

    /// <summary>Lignes d'une photo, ou de toute la base (photoId null), de la plus récente à la plus ancienne.</summary>
    public IReadOnlyList<PrintRecord> GetPrintRecords(long? photoId = null)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = $"SELECT {PrintColumns} FROM print_records "
            + (photoId is null ? string.Empty : "WHERE photo_id = $p ")
            + "ORDER BY coalesce(date, '') DESC, id DESC;";
        if (photoId is not null) cmd.Parameters.AddWithValue("$p", photoId.Value);
        using var r = cmd.ExecuteReader();
        var list = new List<PrintRecord>();
        while (r.Read()) list.Add(ReadPrint(r));
        return list;
    }

    private static PrintRecord ReadPrint(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0),
        PhotoId = r.GetInt64(1),
        Kind = (PrintKind)r.GetInt32(2),
        Date = r.IsDBNull(3) ? null : DateOnly.ParseExact(r.GetString(3), "yyyy-MM-dd", CultureInfo.InvariantCulture),
        Format = r.GetString(4),
        Support = r.GetString(5),
        EditionNumber = r.IsDBNull(6) ? null : r.GetInt32(6),
        EditionSize = r.IsDBNull(7) ? null : r.GetInt32(7),
        Quantity = r.GetInt32(8),
        Price = r.IsDBNull(9) ? null : Math.Round((decimal)r.GetDouble(9), 2),
        Currency = r.GetString(10),
        Client = r.GetString(11),
        Place = r.GetString(12),
        Note = r.GetString(13),
    };

    /// <summary>Valeurs déjà saisies pour un champ (formats, supports, devises, lieux…), les plus fréquentes d'abord.</summary>
    public IReadOnlyList<string> GetPrintFieldValues(string column)
    {
        if (column is not ("format" or "support" or "currency" or "place" or "client")) throw new ArgumentOutOfRangeException(nameof(column));
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = $"SELECT {column} FROM print_records WHERE {column} <> '' GROUP BY {column} ORDER BY count(*) DESC, {column} LIMIT 30;";
        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    }
}
