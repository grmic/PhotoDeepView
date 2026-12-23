using PhotoDeepView.Core.Localization;
using System.Globalization;
using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Search;

namespace PhotoDeepView.Core.Storage;

/// <summary>Base SQLite de PhotoDeepView : photos, métadonnées, liens Lightroom, recherche plein texte (FTS5).</summary>
public sealed partial class PhotoDatabase : IDisposable
{
    public const int SchemaVersion = 34;

    /// <summary>Signature écrite dans l'en-tête SQLite (PRAGMA application_id) : « PDVB ».</summary>
    public const int ApplicationId = 0x50445642;
    private readonly SqliteConnection _connection;

    public PhotoDatabase(string databasePath)
    {
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
        }.ToString());
        _connection.Open();
        // Une base peut venir d'ailleurs (archive importée) : ses vues et déclencheurs ne peuvent pas appeler
        // les fonctions de l'application (règle « schéma non fiable » de SQLite).
        Execute("PRAGMA trusted_schema = OFF;");
        // Minuscules sans accents, pour chercher une partie du nom de fichier ou du chemin (« dsf35 », « eté »).
        _connection.CreateFunction("pdv_fold", (string? text) => Fold(text), isDeterministic: true);
        // Filtre « Emplacements » : le fichier est-il dans ce dossier ?
        _connection.CreateFunction("pdv_under", (string? path, string? root) => Locations.LocationFilter.IsUnder(path, root ?? string.Empty),
            isDeterministic: true);
        EnsureSchema(); // d'abord : vérifie que le fichier est bien à nous avant toute écriture
        Execute("PRAGMA journal_mode = WAL;");
        // 2.10.7 : après chaque point de contrôle, le journal WAL est ramené à 64 Mo au plus (il gardait sinon la taille
        // de son plus gros pic, 822 Mo après une indexation interrompue).
        Execute("PRAGMA journal_size_limit = 67108864;");
    }

    /// <summary>
    /// Recopie le journal WAL dans la base (au démarrage et toutes les heures, en arrière-plan). 2.10.9 : en mode
    /// PASSIVE, qui ne bloque jamais les écritures : en 2.10.7, le mode TRUNCATE, réessayé pendant 30 s tant que la
    /// passe rapide lisait, empêchait celle-ci d'écrire (« database is locked »). Le journal est ramené à 64 Mo par
    /// journal_size_limit et vidé pour de bon à la fermeture. <paramref name="truncate"/> : vider aussi le fichier
    /// (seulement quand rien d'autre ne travaille sur la base). Renvoie true si tout le journal a été recopié.
    /// </summary>
    public bool CheckpointWal(bool truncate = false)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = truncate ? "PRAGMA wal_checkpoint(TRUNCATE);" : "PRAGMA wal_checkpoint(PASSIVE);";
        cmd.CommandTimeout = 1;
        using var r = cmd.ExecuteReader();
        return r.Read() && r.GetInt32(0) == 0 && r.GetInt32(1) == r.GetInt32(2);
    }

    private void EnsureSchema()
    {
        var current = Convert.ToInt32(Scalar("PRAGMA user_version;"), CultureInfo.InvariantCulture);
        if (current > SchemaVersion)
        {
            // Base d'une version plus récente de PhotoDeepView : on refuse de l'ouvrir plutôt que d'y écrire
            // avec un schéma qu'on ne connaît pas. Le fichier n'est pas modifié et il est libéré.
            SqliteConnection.ClearPool(_connection);
            _connection.Dispose();
            throw new NewerDatabaseException(current);
        }
        if (current == SchemaVersion)
        {
            return;
        }

        if (current == 0 && Convert.ToInt64(Scalar("SELECT count(*) FROM sqlite_master;"), CultureInfo.InvariantCulture) > 0)
        {
            // Fichier SQLite qui n'est pas à nous (catalogue Lightroom…) : on n'y touche surtout pas,
            // et on libère vraiment le fichier (sinon le pool de connexions le garde ouvert, ce qui le verrouille sous Windows).
            SqliteConnection.ClearPool(_connection);
            _connection.Dispose();
            throw new InvalidDataException(L.T("Ce fichier n'est pas une base PhotoDeepView."));
        }

        if (current >= 1)
        {
            // Base existante d'une version précédente : copie de sécurité avant de la faire évoluer.
            BackupPath = BackupBeforeMigration(current);
        }

        using var tx = _connection.BeginTransaction();
        if (current < 1)
        {
            MigrateTo1(tx);
            Execute($"PRAGMA application_id = {ApplicationId};", tx);
        }
        if (current < 2)
        {
            MigrateTo2(tx);
        }
        if (current < 3)
        {
            Execute("ALTER TABLE photos ADD COLUMN color_mode INTEGER NOT NULL DEFAULT 0;", tx);
        }
        if (current < 4)
        {
            // Fichiers que l'utilisateur ne veut plus voir indexés.
            Execute("""
                CREATE TABLE exclusions (
                    path      TEXT NOT NULL PRIMARY KEY COLLATE NOCASE,
                    added_utc TEXT NOT NULL
                );
                """, tx);
        }
        if (current < 5)
        {
            // Degré de certitude du lien Lightroom : 0 même fichier, 1 même nom + même date, 2 même nom seulement.
            Execute("ALTER TABLE lightroom_refs ADD COLUMN match_kind INTEGER NOT NULL DEFAULT 0;", tx);
        }
        if (current < 6)
        {
            // Traçabilité de la description : consigne envoyée au modèle et date de rédaction.
            Execute("""
                ALTER TABLE photos ADD COLUMN description_prompt TEXT;
                ALTER TABLE photos ADD COLUMN described_utc TEXT;
                """, tx);
        }
        if (current < 7)
        {
            // Recherche en langage naturel : un vecteur (embedding) par photo, normalisé, en float32.
            Execute("""
                CREATE TABLE embeddings (
                    photo_id    INTEGER PRIMARY KEY REFERENCES photos(id) ON DELETE CASCADE,
                    model       TEXT NOT NULL,
                    text_hash   TEXT NOT NULL,
                    vector      BLOB NOT NULL,
                    updated_utc TEXT NOT NULL
                );
                """, tx);
        }
        if (current < 8)
        {
            // Second vecteur, calculé sur la seule ligne « Mots-clés » : plus net pour les questions courtes.
            Execute("ALTER TABLE embeddings ADD COLUMN keywords_vector BLOB;", tx);
        }
        if (current < 9)
        {
            // Troisième vecteur, sur le sujet principal seul : distingue le sujet du décor (« ciel » en arrière-plan).
            Execute("ALTER TABLE embeddings ADD COLUMN subject_vector BLOB;", tx);
        }
        if (current < 10)
        {
            // Analyse détaillée du contenu : inventaire des éléments visibles (« Corps : visage, mains »), indexé en plein texte.
            Execute("""
                ALTER TABLE photos ADD COLUMN elements TEXT;
                ALTER TABLE photos ADD COLUMN elements_model TEXT;
                ALTER TABLE photos ADD COLUMN elements_utc TEXT;
                ALTER TABLE photos ADD COLUMN elements_edited INTEGER NOT NULL DEFAULT 0;
                ALTER TABLE photos ADD COLUMN elements_updated TEXT;
                DROP TRIGGER IF EXISTS photos_ai;
                DROP TRIGGER IF EXISTS photos_ad;
                DROP TRIGGER IF EXISTS photos_au;
                DROP TABLE IF EXISTS photos_fts;
                CREATE VIRTUAL TABLE photos_fts USING fts5(
                    description, path, elements, content='photos', content_rowid='id', tokenize='unicode61 remove_diacritics 2'
                );
                CREATE TRIGGER photos_ai AFTER INSERT ON photos BEGIN
                    INSERT INTO photos_fts(rowid, description, path, elements) VALUES (new.id, new.description, new.path, new.elements);
                END;
                CREATE TRIGGER photos_ad AFTER DELETE ON photos BEGIN
                    INSERT INTO photos_fts(photos_fts, rowid, description, path, elements)
                    VALUES ('delete', old.id, old.description, old.path, old.elements);
                END;
                CREATE TRIGGER photos_au AFTER UPDATE ON photos BEGIN
                    INSERT INTO photos_fts(photos_fts, rowid, description, path, elements)
                    VALUES ('delete', old.id, old.description, old.path, old.elements);
                    INSERT INTO photos_fts(rowid, description, path, elements) VALUES (new.id, new.description, new.path, new.elements);
                END;
                INSERT INTO photos_fts(photos_fts) VALUES ('rebuild');
                """, tx);
        }
        if (current < 11)
        {
            // Analyse détaillée impossible (réponse illisible, modèle muet) : la photo est passée, avec la raison.
            Execute("ALTER TABLE photos ADD COLUMN elements_error TEXT;", tx);
        }
        if (current < 12)
        {
            // Collections intelligentes : recherches enregistrées, refaites à chaque ouverture.
            Execute("""
                CREATE TABLE collections (
                    id          INTEGER PRIMARY KEY,
                    name        TEXT NOT NULL UNIQUE COLLATE NOCASE,
                    query       TEXT NOT NULL,
                    natural     INTEGER NOT NULL DEFAULT 0,
                    precision   INTEGER NOT NULL DEFAULT 1,
                    created_utc TEXT NOT NULL
                );
                """, tx);
        }
        if (current < 13)
        {
            // Doublons et photos semblables : empreinte visuelle (dHash 64 bits) et netteté.
            Execute("""
                ALTER TABLE photos ADD COLUMN phash INTEGER;
                ALTER TABLE photos ADD COLUMN sharpness REAL;
                CREATE INDEX IF NOT EXISTS ix_photos_sha256 ON photos(sha256);
                """, tx);
        }
        if (current < 14)
        {
            // Personnes : visages détectés en local, signature ArcFace, nom donné par l'utilisateur.
            Execute("""
                CREATE TABLE persons (
                    id          INTEGER PRIMARY KEY,
                    name        TEXT NOT NULL UNIQUE COLLATE NOCASE,
                    created_utc TEXT NOT NULL
                );
                CREATE TABLE faces (
                    id         INTEGER PRIMARY KEY,
                    photo_id   INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                    x REAL NOT NULL, y REAL NOT NULL, w REAL NOT NULL, h REAL NOT NULL,
                    confidence REAL NOT NULL,
                    embedding  BLOB NOT NULL,
                    crop       BLOB,
                    person_id  INTEGER REFERENCES persons(id) ON DELETE SET NULL,
                    ignored    INTEGER NOT NULL DEFAULT 0
                );
                CREATE INDEX ix_faces_photo ON faces(photo_id);
                CREATE INDEX ix_faces_person ON faces(person_id);
                CREATE TABLE face_rejections (
                    face_id   INTEGER NOT NULL REFERENCES faces(id) ON DELETE CASCADE,
                    person_id INTEGER NOT NULL REFERENCES persons(id) ON DELETE CASCADE,
                    PRIMARY KEY (face_id, person_id)
                );
                ALTER TABLE photos ADD COLUMN faces_utc TEXT;
                """, tx);
        }
        if (current < 15)
        {
            // Empreinte visuelle version 2 (dHash horizontal + vertical) : les anciennes empreintes sont recalculées.
            Execute("UPDATE photos SET phash = NULL, sharpness = NULL;", tx);
        }
        if (current < 16)
        {
            // Signature visuelle (photos semblables, recherche par image), calculée avec l'empreinte.
            Execute("ALTER TABLE photos ADD COLUMN visual_signature BLOB;", tx);
        }
        if (current < 17)
        {
            // Séries et projets : des photos choisies par l'utilisateur, dans l'ordre qu'il veut.
            Execute("""
                CREATE TABLE series (
                    id          INTEGER PRIMARY KEY,
                    name        TEXT NOT NULL UNIQUE COLLATE NOCASE,
                    note        TEXT NOT NULL DEFAULT '',
                    created_utc TEXT NOT NULL
                );
                CREATE TABLE series_photos (
                    series_id INTEGER NOT NULL REFERENCES series(id) ON DELETE CASCADE,
                    photo_id  INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                    position  INTEGER NOT NULL,
                    PRIMARY KEY (series_id, photo_id)
                );
                CREATE INDEX ix_series_photos_photo ON series_photos(photo_id);
                """, tx);
        }
        if (current < 18)
        {
            // Thésaurus de mots-clés : arborescence, mots-clés de chaque photo par origine, anciens noms (renommés,
            // fusionnés) et mots-clés écartés (keyword_id NULL), pour que les prochaines synchronisations les respectent.
            Execute("""
                CREATE TABLE keywords (
                    id          INTEGER PRIMARY KEY,
                    name        TEXT NOT NULL,
                    parent_id   INTEGER REFERENCES keywords(id) ON DELETE CASCADE,
                    pinned      INTEGER NOT NULL DEFAULT 0,
                    created_utc TEXT NOT NULL
                );
                CREATE UNIQUE INDEX ux_keywords_name ON keywords(coalesce(parent_id, 0), name COLLATE NOCASE);
                CREATE INDEX ix_keywords_parent ON keywords(parent_id);
                CREATE TABLE photo_keywords (
                    photo_id   INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                    keyword_id INTEGER NOT NULL REFERENCES keywords(id) ON DELETE CASCADE,
                    source     INTEGER NOT NULL,
                    PRIMARY KEY (photo_id, keyword_id, source)
                );
                CREATE INDEX ix_photo_keywords_keyword ON photo_keywords(keyword_id);
                CREATE TABLE keyword_aliases (
                    alias      TEXT NOT NULL PRIMARY KEY,
                    keyword_id INTEGER REFERENCES keywords(id) ON DELETE CASCADE
                );
                """, tx);
        }
        if (current < 19)
        {
            // Textes de publication validés par l'utilisateur : légende, légende pour les réseaux, texte alternatif,
            // un par langue.
            Execute("""
                CREATE TABLE publish_texts (
                    photo_id    INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                    kind        TEXT NOT NULL,
                    language    TEXT NOT NULL,
                    text        TEXT NOT NULL,
                    model       TEXT,
                    updated_utc TEXT NOT NULL,
                    PRIMARY KEY (photo_id, kind, language)
                );
                """, tx);
        }
        if (current < 20)
        {
            // Couleurs dominantes (« RRGGBB:part;… »), calculées avec l'empreinte visuelle.
            Execute("ALTER TABLE photos ADD COLUMN dominant_colors TEXT;", tx);
        }
        if (current < 21)
        {
            // Tirages et ventes de chaque photo ; traductions des descriptions (une par langue).
            Execute("""
                CREATE TABLE print_records (
                    id           INTEGER PRIMARY KEY,
                    photo_id     INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                    kind         INTEGER NOT NULL,
                    date         TEXT,
                    format       TEXT NOT NULL DEFAULT '',
                    support      TEXT NOT NULL DEFAULT '',
                    edition_no   INTEGER,
                    edition_size INTEGER,
                    quantity     INTEGER NOT NULL DEFAULT 1,
                    price        REAL,
                    currency     TEXT NOT NULL DEFAULT '',
                    client       TEXT NOT NULL DEFAULT '',
                    place        TEXT NOT NULL DEFAULT '',
                    note         TEXT NOT NULL DEFAULT '',
                    created_utc  TEXT NOT NULL
                );
                CREATE INDEX ix_print_records_photo ON print_records(photo_id);
                CREATE TABLE description_translations (
                    photo_id    INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                    language    TEXT NOT NULL,
                    text        TEXT NOT NULL,
                    source_hash TEXT NOT NULL,
                    model       TEXT,
                    user_edited INTEGER NOT NULL DEFAULT 0,
                    updated_utc TEXT NOT NULL,
                    PRIMARY KEY (photo_id, language)
                );
                """, tx);
        }
        if (current < 22)
        {
            // Consigne envoyée pour l'analyse détaillée (modifiable depuis la 1.9.3), comme description_prompt.
            Execute("ALTER TABLE photos ADD COLUMN elements_prompt TEXT;", tx);
        }
        if (current < 23)
        {
            // 2.0 : filtre « Emplacements » enregistré avec les collections, et indexation des sites web.
            Execute("""
                ALTER TABLE collections ADD COLUMN locations TEXT;
                CREATE TABLE web_sites (
                    id             INTEGER PRIMARY KEY,
                    url            TEXT NOT NULL UNIQUE,
                    host           TEXT NOT NULL,
                    cache_folder   TEXT NOT NULL,
                    page_limit     INTEGER NOT NULL DEFAULT 200,
                    pages_crawled  INTEGER NOT NULL DEFAULT 0,
                    last_crawl_utc TEXT,
                    created_utc    TEXT NOT NULL
                );
                CREATE TABLE web_images (
                    photo_id        INTEGER PRIMARY KEY REFERENCES photos(id) ON DELETE CASCADE,
                    site_id         INTEGER NOT NULL REFERENCES web_sites(id) ON DELETE CASCADE,
                    image_url       TEXT NOT NULL,
                    page_url        TEXT NOT NULL,
                    alt_text        TEXT,
                    original_id     INTEGER REFERENCES photos(id) ON DELETE SET NULL,
                    match_score     REAL,
                    match_kind      INTEGER NOT NULL DEFAULT 0,
                    fetched_utc     TEXT NOT NULL
                );
                CREATE INDEX ix_web_images_original ON web_images(original_id);
                CREATE INDEX ix_web_images_site ON web_images(site_id);
                CREATE TABLE web_candidates (
                    photo_id     INTEGER NOT NULL REFERENCES web_images(photo_id) ON DELETE CASCADE,
                    candidate_id INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                    score        REAL NOT NULL,
                    ai_verdict   INTEGER,
                    ai_score     REAL,
                    PRIMARY KEY (photo_id, candidate_id)
                );
                CREATE TABLE web_image_pages (
                    photo_id INTEGER NOT NULL REFERENCES web_images(photo_id) ON DELETE CASCADE,
                    page_url TEXT NOT NULL,
                    PRIMARY KEY (photo_id, page_url)
                );
                """, tx);
        }

        if (current < 24)
        {
            // 2.0.1 : une base passée en v23 avec une préversion de la 2.0 n'a pas la table des originaux possibles.
            Execute("""
                CREATE TABLE IF NOT EXISTS web_candidates (
                    photo_id     INTEGER NOT NULL REFERENCES web_images(photo_id) ON DELETE CASCADE,
                    candidate_id INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                    score        REAL NOT NULL,
                    ai_verdict   INTEGER,
                    ai_score     REAL,
                    PRIMARY KEY (photo_id, candidate_id)
                );
                """, tx);
        }

        if (current < 25)
        {
            // 2.2 : durée de chaque réponse du modèle, par serveur et par modèle (fenêtre Performances des modèles).
            Execute("""
                CREATE TABLE IF NOT EXISTS model_timings (
                    id         INTEGER PRIMARY KEY,
                    server     TEXT NOT NULL,
                    model      TEXT NOT NULL,
                    task       TEXT NOT NULL,
                    seconds    REAL NOT NULL,
                    ok         INTEGER NOT NULL,
                    at_utc     TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_model_timings_model ON model_timings(model, server, task);
                """, tx);
        }

        if (current < 26)
        {
            // 2.6 : valeurs techniques pour la recherche avancée, état du fichier d'origine, corbeille,
            // noms de visages en attente (travail humain réappliqué avant la détection des visages).
            Execute("""
                CREATE TABLE IF NOT EXISTS photo_tech (
                    photo_id   INTEGER PRIMARY KEY REFERENCES photos(id) ON DELETE CASCADE,
                    make       TEXT,
                    lens       TEXT,
                    focal_mm   REAL,
                    focal35_mm REAL,
                    aperture   REAL,
                    iso        INTEGER,
                    exposure_s REAL,
                    width      INTEGER,
                    height     INTEGER,
                    rating     INTEGER,
                    label      TEXT
                );
                CREATE TABLE IF NOT EXISTS trash (
                    id          INTEGER PRIMARY KEY,
                    photo_id    INTEGER NOT NULL,
                    path        TEXT NOT NULL,
                    sha256      TEXT NOT NULL,
                    reason      TEXT NOT NULL DEFAULT '',
                    deleted_utc TEXT NOT NULL,
                    payload     TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_trash_deleted ON trash(deleted_utc);
                CREATE TABLE IF NOT EXISTS pending_faces (
                    photo_id INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                    x REAL NOT NULL, y REAL NOT NULL, w REAL NOT NULL, h REAL NOT NULL,
                    person   TEXT,
                    ignored  INTEGER NOT NULL DEFAULT 0
                );
                CREATE INDEX IF NOT EXISTS ix_pending_faces_photo ON pending_faces(photo_id);
                """, tx);
            AddColumnIfMissing("photos", "file_state", "INTEGER NOT NULL DEFAULT 0", tx);
            AddColumnIfMissing("photos", "file_checked_utc", "TEXT", tx);
            AddColumnIfMissing("photos", "moved_to", "TEXT", tx);
            AddColumnIfMissing("collections", "tech_filter", "TEXT", tx);
            if (current >= 1) BackfillTech(tx);
        }

        if (current < 27)
        {
            // 2.7 : requêtes du langage de filtres enregistrées par l'utilisateur, en forme neutre (indépendante de la langue).
            Execute("""
                CREATE TABLE IF NOT EXISTS saved_queries (
                    id          INTEGER PRIMARY KEY,
                    name        TEXT NOT NULL UNIQUE COLLATE NOCASE,
                    query       TEXT NOT NULL,
                    created_utc TEXT NOT NULL
                );
                """, tx);
        }

        if (current < 28)
        {
            // 2.8 : nouvelles descriptions proposées par un autre modèle (à comparer, rien n'est remplacé sans accord)
            // et anciennes descriptions gardées après acceptation, pour revenir en arrière.
            Execute("""
                CREATE TABLE IF NOT EXISTS description_proposals (
                    photo_id          INTEGER PRIMARY KEY REFERENCES photos(id) ON DELETE CASCADE,
                    description       TEXT NOT NULL,
                    language          TEXT,
                    model             TEXT NOT NULL,
                    prompt            TEXT,
                    created_utc       TEXT NOT NULL,
                    old_description   TEXT,
                    old_model         TEXT,
                    old_described_utc TEXT
                );
                CREATE TABLE IF NOT EXISTS description_history (
                    id            INTEGER PRIMARY KEY,
                    photo_id      INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                    description   TEXT,
                    language      TEXT,
                    model         TEXT,
                    prompt        TEXT,
                    described_utc TEXT,
                    replaced_utc  TEXT NOT NULL,
                    batch         TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_description_history_photo ON description_history(photo_id);
                CREATE INDEX IF NOT EXISTS ix_description_history_batch ON description_history(batch);
                """, tx);
        }

        if (current < 29)
        {
            // 2.9.1 : groupes de visages sans nom gardés d'une ouverture à l'autre de la fenêtre Personnes,
            // pour ne comparer que les nouveaux visages (la comparaison complète est quadratique).
            Execute("""
                CREATE TABLE IF NOT EXISTS face_groups (
                    face_id INTEGER PRIMARY KEY REFERENCES faces(id) ON DELETE CASCADE,
                    root    INTEGER NOT NULL
                );
                """, tx);
        }

        if (current < 30)
        {
            // 2.10 : nature de l'image (photo, illustration, dessin, capture d'écran, document, image IA) : chaque indice
            // (métadonnées, analyse de l'image, modèle d'IA), le classement retenu, et le choix fait à la main.
            Execute("""
                CREATE TABLE IF NOT EXISTS photo_nature (
                    photo_id        INTEGER PRIMARY KEY REFERENCES photos(id) ON DELETE CASCADE,
                    nature          INTEGER NOT NULL DEFAULT 0,
                    confidence      REAL NOT NULL DEFAULT 0,
                    source          INTEGER NOT NULL DEFAULT 0,
                    reason          TEXT,
                    meta_nature     INTEGER,
                    meta_confidence REAL,
                    meta_reason     TEXT,
                    look_nature     INTEGER,
                    look_confidence REAL,
                    look_reason     TEXT,
                    ai_nature       INTEGER,
                    ai_model        TEXT,
                    user_edited     INTEGER NOT NULL DEFAULT 0,
                    checked_utc     TEXT,
                    updated_utc     TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_photo_nature_nature ON photo_nature(nature);
                """, tx);
        }

        if (current < 31)
        {
            // 2.10.8 : fichiers vides ou abîmés (début rempli de zéros), notés pour ne plus les relire à chaque indexation
            // tant que leur taille et leur date ne changent pas. Les fichiers eux-mêmes ne sont jamais touchés.
            Execute("""
                CREATE TABLE IF NOT EXISTS damaged_files (
                    path         TEXT PRIMARY KEY,
                    size_bytes   INTEGER NOT NULL,
                    modified_utc TEXT NOT NULL,
                    reason       TEXT NOT NULL,
                    checked_utc  TEXT NOT NULL
                );
                """, tx);
        }

        if (current < 32)
        {
            // 2.10.13 : sous Windows et macOS, « D:\Photos\a.jpg » et « d:\photos\a.jpg » sont le même fichier. Index pour
            // le retrouver sans tenir compte de la casse, et ne plus l'indexer deux fois.
            Execute("CREATE INDEX IF NOT EXISTS ix_photos_path_nocase ON photos(path COLLATE NOCASE);", tx);
        }

        if (current < 33)
        {
            // 2.11.1 : date de la première indexation, affichée dans la liste triée par date d'indexation. Les photos déjà
            // en base n'en ont pas : on reprend la date de leur dernière écriture, la meilleure approximation connue.
            AddColumnIfMissing("photos", "indexed_utc", "TEXT", tx);
            Execute("UPDATE photos SET indexed_utc = updated_utc WHERE indexed_utc IS NULL;", tx);
        }

        if (current < 34)
        {
            // 2.13 : anciens inventaires des éléments visibles, gardés quand une nouvelle analyse les remplace.
            Execute("""
                CREATE TABLE IF NOT EXISTS elements_history (
                    id           INTEGER PRIMARY KEY,
                    photo_id     INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                    elements     TEXT,
                    model        TEXT,
                    prompt       TEXT,
                    elements_utc TEXT,
                    edited       INTEGER NOT NULL DEFAULT 0,
                    replaced_utc TEXT NOT NULL,
                    batch        TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_elements_history_photo ON elements_history(photo_id);
                """, tx);
        }

        Execute($"PRAGMA user_version = {SchemaVersion};", tx);
        tx.Commit();
        if (current >= 1 && Convert.ToInt64(Scalar("PRAGMA application_id;"), CultureInfo.InvariantCulture) == 0)
        {
            Execute($"PRAGMA application_id = {ApplicationId};");
        }
    }

    /// <summary>Ajoute une colonne si elle n'existe pas encore (migration qu'on peut rejouer sans erreur).</summary>
    private void AddColumnIfMissing(string table, string column, string definition, SqliteTransaction tx)
    {
        if (Convert.ToInt64(Scalar2Tx($"SELECT count(*) FROM pragma_table_info('{table}') WHERE name = $c;", tx, ("$c", column)),
                CultureInfo.InvariantCulture) == 0)
        {
            Execute($"ALTER TABLE {table} ADD COLUMN {column} {definition};", tx);
        }
    }

    private void MigrateTo1(SqliteTransaction tx) =>
        Execute("""
            CREATE TABLE IF NOT EXISTS photos (
                id                   INTEGER PRIMARY KEY,
                path                 TEXT NOT NULL UNIQUE,
                sha256               TEXT NOT NULL,
                size_bytes           INTEGER NOT NULL,
                modified_utc         TEXT NOT NULL,
                taken_at             TEXT,
                camera_model         TEXT,
                latitude             REAL,
                longitude            REAL,
                description          TEXT,
                description_language TEXT,
                description_model    TEXT,
                status               INTEGER NOT NULL DEFAULT 0,
                updated_utc          TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_photos_sha256 ON photos(sha256);
            CREATE INDEX IF NOT EXISTS ix_photos_status ON photos(status);

            CREATE TABLE IF NOT EXISTS metadata (
                photo_id  INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                directory TEXT NOT NULL,
                tag       TEXT NOT NULL,
                value     TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_metadata_photo ON metadata(photo_id);

            CREATE TABLE IF NOT EXISTS lightroom_refs (
                photo_id     INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                catalog_path TEXT NOT NULL,
                lr_file_id   INTEGER NOT NULL,
                lr_path      TEXT NOT NULL,
                PRIMARY KEY (photo_id, catalog_path, lr_file_id)
            );

            CREATE VIRTUAL TABLE IF NOT EXISTS photos_fts USING fts5(
                description, path, content='photos', content_rowid='id', tokenize='unicode61 remove_diacritics 2'
            );
            CREATE TRIGGER IF NOT EXISTS photos_ai AFTER INSERT ON photos BEGIN
                INSERT INTO photos_fts(rowid, description, path) VALUES (new.id, new.description, new.path);
            END;
            CREATE TRIGGER IF NOT EXISTS photos_ad AFTER DELETE ON photos BEGIN
                INSERT INTO photos_fts(photos_fts, rowid, description, path) VALUES ('delete', old.id, old.description, old.path);
            END;
            CREATE TRIGGER IF NOT EXISTS photos_au AFTER UPDATE ON photos BEGIN
                INSERT INTO photos_fts(photos_fts, rowid, description, path) VALUES ('delete', old.id, old.description, old.path);
                INSERT INTO photos_fts(rowid, description, path) VALUES (new.id, new.description, new.path);
            END;
            """, tx);

    /// <summary>Version 2 : modifications de l'utilisateur protégées, réponses du chat enregistrées.</summary>
    private void MigrateTo2(SqliteTransaction tx) =>
        Execute("""
            ALTER TABLE photos ADD COLUMN user_edited INTEGER NOT NULL DEFAULT 0;

            CREATE TABLE annotations (
                id          INTEGER PRIMARY KEY,
                photo_id    INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                title       TEXT NOT NULL,
                prompt      TEXT NOT NULL,
                content     TEXT NOT NULL,
                model       TEXT,
                created_utc TEXT NOT NULL
            );
            CREATE INDEX ix_annotations_photo ON annotations(photo_id);

            CREATE VIRTUAL TABLE annotations_fts USING fts5(
                title, content, content='annotations', content_rowid='id', tokenize='unicode61 remove_diacritics 2'
            );
            CREATE TRIGGER annotations_ai AFTER INSERT ON annotations BEGIN
                INSERT INTO annotations_fts(rowid, title, content) VALUES (new.id, new.title, new.content);
            END;
            CREATE TRIGGER annotations_ad AFTER DELETE ON annotations BEGIN
                INSERT INTO annotations_fts(annotations_fts, rowid, title, content) VALUES ('delete', old.id, old.title, old.content);
            END;
            CREATE TRIGGER annotations_au AFTER UPDATE ON annotations BEGIN
                INSERT INTO annotations_fts(annotations_fts, rowid, title, content) VALUES ('delete', old.id, old.title, old.content);
                INSERT INTO annotations_fts(rowid, title, content) VALUES (new.id, new.title, new.content);
            END;
            """, tx);

    /// <summary>
    /// Vrai si le fichier est une base PhotoDeepView (ou un fichier vide, utilisable comme nouvelle base).
    /// Ouvre le fichier en lecture seule, sans rien modifier.
    /// </summary>
    public static bool IsPhotoDeepViewDatabase(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }
        if (new FileInfo(path).Length == 0)
        {
            return true;
        }

        try
        {
            using var c = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString());
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA application_id;";
            if (Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) == ApplicationId)
            {
                return true;
            }
            // Bases créées avant l'ajout de la signature : table photos avec sa colonne sha256.
            cmd.CommandText = "SELECT count(*) FROM pragma_table_info('photos') WHERE name = 'sha256';";
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) == 1;
        }
        catch (SqliteException)
        {
            return false; // pas un fichier SQLite
        }
    }

    public string FilePath => _connection.DataSource;

    /// <summary>Copie de sécurité faite à l'ouverture, avant une mise à jour du schéma (null si aucune).</summary>
    public string? BackupPath { get; private set; }

    /// <summary>
    /// Copie la base telle quelle à côté d'elle (ex. photodeepview.db.v5.bak) avant migration.
    /// Une copie existante n'est jamais écrasée : on ajoute un numéro.
    /// </summary>
    private string? BackupBeforeMigration(int fromVersion)
    {
        var source = _connection.DataSource;
        if (string.IsNullOrEmpty(source) || source == ":memory:")
        {
            return null;
        }

        var target = $"{source}.v{fromVersion}.bak";
        for (var n = 2; File.Exists(target); n++)
        {
            target = $"{source}.v{fromVersion}-{n}.bak";
        }

        using (var backup = new SqliteConnection(new SqliteConnectionStringBuilder
               {
                   DataSource = target,
                   Mode = SqliteOpenMode.ReadWriteCreate,
                   Pooling = false,
               }.ToString()))
        {
            backup.Open();
            _connection.BackupDatabase(backup); // copie cohérente, y compris le contenu du journal WAL
        }
        return target;
    }

    /// <summary>Insère ou met à jour une photo (clé : chemin) et renvoie son identifiant.</summary>
    public long UpsertPhoto(PhotoRecord photo)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO photos (path, sha256, size_bytes, modified_utc, taken_at, camera_model, latitude, longitude,
                                description, description_language, description_model, description_prompt, described_utc,
                                status, user_edited, color_mode, updated_utc, indexed_utc)
            VALUES ($path, $sha, $size, $mod, $taken, $camera, $lat, $lon, $desc, $lang, $model, $prompt, $described,
                    $status, $edited, $color, $now, $now)
            ON CONFLICT(path) DO UPDATE SET
                sha256 = excluded.sha256, size_bytes = excluded.size_bytes, modified_utc = excluded.modified_utc,
                taken_at = excluded.taken_at, camera_model = excluded.camera_model,
                latitude = excluded.latitude, longitude = excluded.longitude,
                description = excluded.description, description_language = excluded.description_language,
                description_model = excluded.description_model, description_prompt = excluded.description_prompt,
                described_utc = excluded.described_utc, status = excluded.status,
                user_edited = excluded.user_edited, color_mode = excluded.color_mode, updated_utc = excluded.updated_utc
            RETURNING id;
            """;
        cmd.Parameters.AddWithValue("$path", photo.Path);
        cmd.Parameters.AddWithValue("$sha", photo.Sha256);
        cmd.Parameters.AddWithValue("$size", photo.SizeBytes);
        cmd.Parameters.AddWithValue("$mod", photo.ModifiedUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$taken", (object?)photo.TakenAt?.ToString("O", CultureInfo.InvariantCulture) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$camera", (object?)photo.CameraModel ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$lat", (object?)photo.Latitude ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$lon", (object?)photo.Longitude ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$desc", (object?)photo.Description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$lang", (object?)photo.DescriptionLanguage ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$model", (object?)photo.DescriptionModel ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$prompt", (object?)photo.DescriptionPrompt ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$described", (object?)photo.DescribedUtc?.ToString("O", CultureInfo.InvariantCulture) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$status", (int)photo.Status);
        cmd.Parameters.AddWithValue("$edited", photo.UserEdited ? 1 : 0);
        cmd.Parameters.AddWithValue("$color", (int)photo.ColorMode);
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public PhotoRecord? GetById(long id) => QueryPhotos("WHERE id = $id", ("$id", id)).FirstOrDefault();

    /// <summary>Inventaire des éléments visibles d'une photo (vide si elle n'a pas été analysée).</summary>
    public Content.PhotoElements GetElements(long id)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT elements, elements_model, elements_utc, elements_edited, elements_updated, elements_error FROM photos WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return Content.PhotoElements.None;
        return new Content.PhotoElements(
            Content.PhotoElements.Parse(r.IsDBNull(0) ? null : r.GetString(0)),
            r.IsDBNull(1) ? null : r.GetString(1),
            r.IsDBNull(2) ? null : DateTimeOffset.Parse(r.GetString(2), CultureInfo.InvariantCulture),
            r.GetInt32(3) != 0,
            r.IsDBNull(4) ? null : r.GetString(4))
        {
            Error = r.IsDBNull(5) ? null : r.GetString(5),
        };
    }

    /// <summary>
    /// Enregistre l'inventaire établi par le modèle. Rien n'est écrit si l'inventaire a changé depuis <paramref name="expectedStamp"/>,
    /// ni s'il a été corrigé à la main et que <paramref name="overwriteUserEdited"/> est faux.
    /// Avec <paramref name="historyBatch"/>, l'inventaire remplacé est gardé dans l'historique sous ce lot.
    /// </summary>
    public bool SetAiElements(long id, IReadOnlyList<Content.ElementGroup> groups, string model, string? expectedStamp,
        bool overwriteUserEdited = false, string? prompt = null, string? historyBatch = null)
    {
        var now = Iso(DateTimeOffset.UtcNow);
        using var tx = _connection.BeginTransaction();
        if (historyBatch is not null) KeepElements(id, now, historyBatch, tx);
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE photos SET elements = $e, elements_model = $model, elements_utc = $now, elements_edited = 0, elements_updated = $now,
                elements_error = NULL, elements_prompt = $prompt
            WHERE id = $id
              AND coalesce(elements_updated, '') = coalesce($stamp, '')
              AND (elements_edited = 0 OR $overwrite = 1);
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$e", Content.PhotoElements.Format(groups));
        cmd.Parameters.AddWithValue("$model", model);
        cmd.Parameters.AddWithValue("$stamp", (object?)expectedStamp ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$overwrite", overwriteUserEdited ? 1 : 0);
        cmd.Parameters.AddWithValue("$prompt", (object?)prompt ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$now", now);
        if (cmd.ExecuteNonQuery() != 1) return false; // rien n'est écrit, l'historique non plus
        if (historyBatch is not null) TrimVersions("elements_history", id, tx);
        tx.Commit();
        return true;
    }

    /// <summary>Consigne envoyée lors de la dernière analyse détaillée de la photo (null avant la 1.9.3 ou sans analyse).</summary>
    public string? GetElementsPrompt(long id) => Scalar2("SELECT elements_prompt FROM photos WHERE id = $id;", ("$id", id)) as string;

    /// <summary>Enregistre l'inventaire corrigé par l'utilisateur ; une nouvelle analyse ne l'écrasera pas sans confirmation.</summary>
    public void SetElementsByUser(long id, IReadOnlyList<Content.ElementGroup> groups) =>
        Execute("""
            UPDATE photos SET elements = $e, elements_edited = 1, elements_updated = $now WHERE id = $id;
            """, null,
            ("$id", id),
            ("$e", (object?)(groups.Count == 0 ? null : Content.PhotoElements.Format(groups)) ?? DBNull.Value),
            ("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)));

    /// <summary>
    /// Enregistre l'échec de l'analyse détaillée d'une photo, pour la passer sans boucler. L'inventaire existant
    /// n'est pas touché ; une analyse réussie plus tard efface l'échec.
    /// </summary>
    public void SetElementsError(long id, string error, string model) =>
        Execute("UPDATE photos SET elements_error = $err, elements_model = coalesce(elements_model, $model) WHERE id = $id;", null,
            ("$id", id), ("$err", error), ("$model", model));

    /// <summary>
    /// Photos pas encore analysées en détail (pour « analyser toute la base »). Celles dont l'analyse a échoué
    /// ne sont reprises que si <paramref name="includeFailed"/> est vrai.
    /// </summary>
    public IReadOnlyList<long> IdsWithoutElements(bool includeFailed = false)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT id FROM photos WHERE elements_utc IS NULL AND elements_edited = 0"
            + (includeFailed ? "" : " AND elements_error IS NULL") + " ORDER BY id;";
        using var r = cmd.ExecuteReader();
        var ids = new List<long>();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }

    /// <summary>
    /// Photos dont l'inventaire des éléments visibles contient les critères de la question, la plus complète d'abord.
    /// C'est un signal fort : l'élément a été vu sur l'image, pas seulement cité dans une phrase.
    /// </summary>
    public IReadOnlyList<long> ElementRanking(string query, int limit = 100)
    {
        var concepts = FrenchLexicon.Concepts(query);
        var covered = new Dictionary<long, int>();
        foreach (var concept in concepts)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT rowid FROM photos_fts WHERE photos_fts MATCH $q LIMIT 5000;";
            cmd.Parameters.AddWithValue("$q", "elements : (" + OrQuery(concept) + ")");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetInt64(0);
                covered[id] = covered.GetValueOrDefault(id) + 1;
            }
        }
        return covered.OrderByDescending(p => p.Value).ThenBy(p => p.Key).Take(limit).Select(p => p.Key).ToList();
    }

    /// <summary>Nom de fichier de quelques photos (pour afficher l'avancement d'une tâche de fond).</summary>
    public IReadOnlyDictionary<long, string> GetFileNames(IEnumerable<long> ids)
    {
        var wanted = ids.ToHashSet();
        var names = new Dictionary<long, string>();
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT id, path FROM photos;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var id = r.GetInt64(0);
            if (wanted.Contains(id)) names[id] = System.IO.Path.GetFileName(r.GetString(1).Replace('\\', '/'));
        }
        return names;
    }

    /// <summary>Enregistre l'empreinte visuelle d'une photo (doublons et photos semblables).</summary>
    public void SetFingerprint(long id, Duplicates.VisualFingerprint fingerprint) =>
        Execute("""
            UPDATE photos SET phash = $h, sharpness = $s, visual_signature = coalesce($v, visual_signature),
                dominant_colors = coalesce($c, dominant_colors) WHERE id = $id;
            """, null,
            ("$id", id), ("$h", unchecked((long)fingerprint.Hash)), ("$s", fingerprint.Sharpness),
            ("$v", fingerprint.Signature is { } v ? Similarity.ImageSignature.ToBytes(v) : DBNull.Value),
            ("$c", fingerprint.Colors is { } c ? ColorAnalysis.DominantColors.Serialize(c) : DBNull.Value));

    /// <summary>L'empreinte et la signature visuelle sont calculées (sinon, une indexation les complète).</summary>
    public bool HasFingerprint(long id) =>
        Convert.ToInt64(Scalar2("SELECT count(*) FROM photos WHERE id = $id AND phash IS NOT NULL AND visual_signature IS NOT NULL AND dominant_colors IS NOT NULL;", ("$id", id)), CultureInfo.InvariantCulture) > 0;

    /// <summary>Signatures visuelles de toutes les photos qui en ont une.</summary>
    public IReadOnlyList<(long Id, float[] Signature)> GetVisualSignatures()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT id, visual_signature FROM photos WHERE visual_signature IS NOT NULL;";
        using var r = cmd.ExecuteReader();
        var rows = new List<(long, float[])>();
        while (r.Read())
        {
            if (Similarity.ImageSignature.FromBytes((byte[])r.GetValue(1)) is { } s) rows.Add((r.GetInt64(0), s));
        }
        return rows;
    }

    public float[]? GetVisualSignature(long id) =>
        Scalar2("SELECT visual_signature FROM photos WHERE id = $id;", ("$id", id)) is byte[] b ? Similarity.ImageSignature.FromBytes(b) : null;

    /// <summary>Nombre de photos sans empreinte (dHash) : elles ne sont pas comparées dans les doublons.</summary>
    public int CountWithoutHash() =>
        Convert.ToInt32(Scalar("SELECT count(*) FROM photos WHERE phash IS NULL;"), CultureInfo.InvariantCulture);

    /// <summary>Nombre de photos sans signature visuelle (indexées avant la 1.4).</summary>
    public int CountWithoutVisualSignature() =>
        Convert.ToInt32(Scalar("SELECT count(*) FROM photos WHERE visual_signature IS NULL;"), CultureInfo.InvariantCulture);

    /// <summary>Date de prise de vue de chaque photo (null si inconnue), pour la frise chronologique.</summary>
    public IReadOnlyList<(long Id, DateTimeOffset? TakenAt)> GetTakenDates()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT id, taken_at FROM photos;";
        using var r = cmd.ExecuteReader();
        var rows = new List<(long, DateTimeOffset?)>();
        while (r.Read())
        {
            DateTimeOffset? taken = !r.IsDBNull(1) && DateTimeOffset.TryParse(r.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
            rows.Add((r.GetInt64(0), taken));
        }
        return rows;
    }

    /// <summary>Couleurs dominantes de toutes les photos qui en ont.</summary>
    public IReadOnlyList<(long Id, IReadOnlyList<ColorAnalysis.DominantColor> Colors)> GetDominantColors()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT id, dominant_colors FROM photos WHERE dominant_colors IS NOT NULL;";
        using var r = cmd.ExecuteReader();
        var rows = new List<(long, IReadOnlyList<ColorAnalysis.DominantColor>)>();
        while (r.Read()) rows.Add((r.GetInt64(0), ColorAnalysis.DominantColors.Parse(r.GetString(1))));
        return rows;
    }

    public IReadOnlyList<ColorAnalysis.DominantColor> GetDominantColors(long id) =>
        ColorAnalysis.DominantColors.Parse(Scalar2("SELECT dominant_colors FROM photos WHERE id = $id;", ("$id", id)) as string);

    /// <summary>Nombre de photos sans couleurs dominantes (indexées avant la 1.8).</summary>
    public int CountWithoutDominantColors() =>
        Convert.ToInt32(Scalar("SELECT count(*) FROM photos WHERE dominant_colors IS NULL;"), CultureInfo.InvariantCulture);

    /// <summary>Photos sans empreinte visuelle (indexées avant la v0.4, ou format illisible).</summary>
    public IReadOnlyList<long> IdsWithoutFingerprint()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT id FROM photos WHERE phash IS NULL OR visual_signature IS NULL OR dominant_colors IS NULL ORDER BY id;";
        using var r = cmd.ExecuteReader();
        var ids = new List<long>();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }

    /// <summary>Toutes les photos qui ont une empreinte visuelle, pour chercher les doublons.</summary>
    public IReadOnlyList<Duplicates.FingerprintRow> GetFingerprints()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, path, sha256, phash, coalesce(sharpness, 0), size_bytes, taken_at, camera_model,
                   description IS NOT NULL AND description <> '', user_edited
            FROM photos WHERE phash IS NOT NULL;
            """;
        using var r = cmd.ExecuteReader();
        var rows = new List<Duplicates.FingerprintRow>();
        while (r.Read())
        {
            rows.Add(new Duplicates.FingerprintRow(r.GetInt64(0), r.GetString(1), r.GetString(2), unchecked((ulong)r.GetInt64(3)),
                r.GetDouble(4), r.GetInt64(5),
                r.IsDBNull(6) ? null : DateTimeOffset.Parse(r.GetString(6), CultureInfo.InvariantCulture),
                r.IsDBNull(7) ? null : r.GetString(7), r.GetInt64(8) != 0, r.GetInt64(9) != 0));
        }
        return rows;
    }

    // ---------- Personnes (visages) ----------

    /// <summary>
    /// Remplace les visages d'une photo par ceux qui viennent d'être détectés. Un nouveau visage qui recouvre
    /// un ancien garde son nom, son état « ignoré » et les refus de l'utilisateur.
    /// </summary>
    public void ReplaceFaces(long photoId, IReadOnlyList<Faces.DetectedFace> faces)
    {
        var old = GetFacesOfPhoto(photoId);
        var oldRejections = new Dictionary<long, List<long>>();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = "SELECT r.face_id, r.person_id FROM face_rejections r JOIN faces f ON f.id = r.face_id WHERE f.photo_id = $p;";
            cmd.Parameters.AddWithValue("$p", photoId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (!oldRejections.TryGetValue(r.GetInt64(0), out var list)) oldRejections[r.GetInt64(0)] = list = [];
                list.Add(r.GetInt64(1));
            }
        }
        using var tx = _connection.BeginTransaction();
        Execute("DELETE FROM faces WHERE photo_id = $p;", tx, ("$p", photoId));
        foreach (var face in faces)
        {
            var previous = old
                .Select(o => (Face: o, Overlap: Faces.FaceClustering.Overlap(o.X, o.Y, o.Width, o.Height, face.X, face.Y, face.Width, face.Height)))
                .Where(o => o.Overlap >= 0.5f)
                .OrderByDescending(o => o.Overlap)
                .Select(o => o.Face)
                .FirstOrDefault();
            using var cmd = _connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO faces (photo_id, x, y, w, h, confidence, embedding, crop, person_id, ignored)
                VALUES ($p, $x, $y, $w, $h, $c, $e, $crop, $person, $ignored) RETURNING id;
                """;
            cmd.Parameters.AddWithValue("$p", photoId);
            cmd.Parameters.AddWithValue("$x", face.X);
            cmd.Parameters.AddWithValue("$y", face.Y);
            cmd.Parameters.AddWithValue("$w", face.Width);
            cmd.Parameters.AddWithValue("$h", face.Height);
            cmd.Parameters.AddWithValue("$c", face.Confidence);
            cmd.Parameters.AddWithValue("$e", Faces.FaceClustering.ToBlob(face.Embedding));
            cmd.Parameters.AddWithValue("$crop", face.Crop);
            cmd.Parameters.AddWithValue("$person", (object?)previous?.PersonId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ignored", previous?.Ignored == true ? 1 : 0);
            var id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            if (previous is not null && oldRejections.TryGetValue(previous.Id, out var rejected))
            {
                foreach (var person in rejected)
                {
                    Execute("INSERT OR IGNORE INTO face_rejections (face_id, person_id) VALUES ($f, $pe);", tx, ("$f", id), ("$pe", person));
                }
            }
        }
        Execute("UPDATE photos SET faces_utc = $now WHERE id = $p;", tx,
            ("$p", photoId), ("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)));
        tx.Commit();
        ApplyPendingFaces(photoId); // 2.6 : noms réappliqués depuis une sauvegarde du travail humain
    }

    /// <summary>Vrai si la recherche de visages a déjà été faite sur cette photo (même sans résultat).</summary>
    public bool HasFaceAnalysis(long id) =>
        Convert.ToInt64(Scalar2("SELECT count(*) FROM photos WHERE id = $id AND faces_utc IS NOT NULL;", ("$id", id)), CultureInfo.InvariantCulture) > 0;

    /// <summary>Photos où les visages n'ont pas encore été cherchés.</summary>
    public IReadOnlyList<long> IdsWithoutFaceAnalysis()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT id FROM photos WHERE faces_utc IS NULL ORDER BY id;";
        using var r = cmd.ExecuteReader();
        var ids = new List<long>();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }

    public IReadOnlyList<Faces.FaceRow> GetFaces() => QueryFaces(string.Empty);

    public IReadOnlyList<Faces.FaceRow> GetFacesOfPhoto(long photoId) => QueryFaces("WHERE photo_id = $p", ("$p", photoId));

    private List<Faces.FaceRow> QueryFaces(string where, params (string Name, object Value)[] parameters)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = $"SELECT id, photo_id, x, y, w, h, confidence, embedding, person_id, ignored FROM faces {where} ORDER BY id;";
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        using var r = cmd.ExecuteReader();
        var faces = new List<Faces.FaceRow>();
        while (r.Read())
        {
            faces.Add(new Faces.FaceRow(r.GetInt64(0), r.GetInt64(1), r.GetFloat(2), r.GetFloat(3), r.GetFloat(4), r.GetFloat(5),
                r.GetFloat(6), Faces.FaceClustering.FromBlob((byte[])r[7]), r.IsDBNull(8) ? null : r.GetInt64(8), r.GetInt64(9) != 0));
        }
        return faces;
    }

    /// <summary>Vignette JPEG d'un visage.</summary>
    public byte[]? GetFaceCrop(long faceId) => Scalar2("SELECT crop FROM faces WHERE id = $id;", ("$id", faceId)) as byte[];

    /// <summary>Personnes nommées, par ordre alphabétique, avec leur nombre de visages et de photos.</summary>
    public IReadOnlyList<Faces.Person> GetPersons()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT pe.id, pe.name, count(f.id), count(DISTINCT f.photo_id)
            FROM persons pe LEFT JOIN faces f ON f.person_id = pe.id
            GROUP BY pe.id ORDER BY pe.name COLLATE NOCASE;
            """;
        using var r = cmd.ExecuteReader();
        var persons = new List<Faces.Person>();
        while (r.Read()) persons.Add(new Faces.Person(r.GetInt64(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3)));
        return persons;
    }

    /// <summary>Noms des personnes reconnues sur une photo.</summary>
    public IReadOnlyList<string> GetPersonNamesOfPhoto(long photoId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT DISTINCT pe.name FROM faces f JOIN persons pe ON pe.id = f.person_id
            WHERE f.photo_id = $p ORDER BY pe.name COLLATE NOCASE;
            """;
        cmd.Parameters.AddWithValue("$p", photoId);
        using var r = cmd.ExecuteReader();
        var names = new List<string>();
        while (r.Read()) names.Add(r.GetString(0));
        return names;
    }

    /// <summary>Identifiant de la personne de ce nom (casse et accents ignorés), créée si besoin.</summary>
    public long GetOrCreatePerson(string name)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("Le nom est vide.", nameof(name));
        // Même nom aux accents et à la casse près (« élodie », « Elodie ») : même personne.
        if (Scalar2("SELECT id FROM persons WHERE pdv_fold(name) = pdv_fold($n) ORDER BY id LIMIT 1;", ("$n", name)) is long existing)
        {
            return existing;
        }
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO persons (name, created_utc) VALUES ($n, $now)
            ON CONFLICT(name) DO UPDATE SET name = persons.name RETURNING id;
            """;
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>Donne un nom à des visages (null : retire le nom). Le choix de l'utilisateur annule un refus précédent.</summary>
    public void AssignFaces(IEnumerable<long> faceIds, long? personId)
    {
        using var tx = _connection.BeginTransaction();
        foreach (var id in faceIds.Distinct())
        {
            Execute("UPDATE faces SET person_id = $pe, ignored = 0 WHERE id = $id;", tx, ("$id", id), ("$pe", (object?)personId ?? DBNull.Value));
            if (personId is not null)
            {
                Execute("DELETE FROM face_rejections WHERE face_id = $id AND person_id = $pe;", tx, ("$id", id), ("$pe", personId.Value));
            }
        }
        tx.Commit();
    }

    /// <summary>« Ce n'est pas cette personne » : le visage perd ce nom et ne lui sera plus proposé.</summary>
    public void RejectFace(long faceId, long personId)
    {
        using var tx = _connection.BeginTransaction();
        Execute("INSERT OR IGNORE INTO face_rejections (face_id, person_id) VALUES ($f, $pe);", tx, ("$f", faceId), ("$pe", personId));
        Execute("UPDATE faces SET person_id = NULL WHERE id = $f AND person_id = $pe;", tx, ("$f", faceId), ("$pe", personId));
        tx.Commit();
    }

    public IReadOnlySet<(long FaceId, long PersonId)> GetFaceRejections()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT face_id, person_id FROM face_rejections;";
        using var r = cmd.ExecuteReader();
        var set = new HashSet<(long, long)>();
        while (r.Read()) set.Add((r.GetInt64(0), r.GetInt64(1)));
        return set;
    }

    /// <summary>Groupes de visages sans nom calculés la dernière fois : visage → groupe (2.9.1).</summary>
    public Dictionary<long, long> GetFaceGroups()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT face_id, root FROM face_groups;";
        using var r = cmd.ExecuteReader();
        var groups = new Dictionary<long, long>();
        while (r.Read()) groups[r.GetInt64(0)] = r.GetInt64(1);
        return groups;
    }

    /// <summary>Remplace les groupes enregistrés par ceux qui viennent d'être calculés.</summary>
    public void SaveFaceGroups(IReadOnlyDictionary<long, long> groups)
    {
        using var tx = _connection.BeginTransaction();
        Execute("DELETE FROM face_groups;", tx);
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO face_groups (face_id, root) SELECT $f, $r WHERE EXISTS (SELECT 1 FROM faces WHERE id = $f);";
        var f = cmd.Parameters.Add("$f", Microsoft.Data.Sqlite.SqliteType.Integer);
        var root = cmd.Parameters.Add("$r", Microsoft.Data.Sqlite.SqliteType.Integer);
        foreach (var (face, group) in groups)
        {
            f.Value = face;
            root.Value = group;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>« Recalculer les groupes » : la prochaine ouverture compare de nouveau tous les visages.</summary>
    public void ClearFaceGroups() => Execute("DELETE FROM face_groups;", null);

    /// <summary>Visages sans intérêt (passants, affiches) : plus proposés, sans être supprimés.</summary>
    public void IgnoreFaces(IEnumerable<long> faceIds, bool ignored = true)
    {
        using var tx = _connection.BeginTransaction();
        foreach (var id in faceIds.Distinct())
        {
            Execute("UPDATE faces SET ignored = $i, person_id = CASE WHEN $i = 1 THEN NULL ELSE person_id END WHERE id = $id;", tx,
                ("$id", id), ("$i", ignored ? 1 : 0));
        }
        tx.Commit();
    }

    /// <summary>Renomme une personne ; si le nouveau nom existe déjà, les deux personnes sont fusionnées.</summary>
    public long RenamePerson(long personId, string newName)
    {
        newName = newName.Trim();
        if (newName.Length == 0) throw new ArgumentException("Le nom est vide.", nameof(newName));
        var existing = Scalar2("SELECT id FROM persons WHERE pdv_fold(name) = pdv_fold($n) AND id <> $id ORDER BY id LIMIT 1;", ("$n", newName), ("$id", personId));
        using var tx = _connection.BeginTransaction();
        if (existing is long target)
        {
            Execute("UPDATE faces SET person_id = $t WHERE person_id = $id;", tx, ("$t", target), ("$id", personId));
            Execute("INSERT OR IGNORE INTO face_rejections (face_id, person_id) SELECT face_id, $t FROM face_rejections WHERE person_id = $id;", tx,
                ("$t", target), ("$id", personId));
            Execute("DELETE FROM persons WHERE id = $id;", tx, ("$id", personId));
            tx.Commit();
            return target;
        }
        Execute("UPDATE persons SET name = $n WHERE id = $id;", tx, ("$n", newName), ("$id", personId));
        tx.Commit();
        return personId;
    }

    /// <summary>Oublie une personne : ses visages redeviennent anonymes. Les photos ne sont pas touchées.</summary>
    public void DeletePerson(long personId) => Execute("DELETE FROM persons WHERE id = $id;", null, ("$id", personId));

    /// <summary>Photos où apparaît une personne, les plus récentes d'abord.</summary>
    public IReadOnlyList<long> PhotoIdsOfPerson(long personId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT DISTINCT photo_id FROM faces WHERE person_id = $pe ORDER BY photo_id DESC;";
        cmd.Parameters.AddWithValue("$pe", personId);
        using var r = cmd.ExecuteReader();
        var ids = new List<long>();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }

    private object? Scalar2(string sql, params (string Name, object Value)[] parameters)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        return cmd.ExecuteScalar();
    }

    /// <summary>Collections intelligentes de la base, par nom.</summary>
    public IReadOnlyList<SmartCollection> GetCollections()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT id, name, query, natural, precision, created_utc, locations, tech_filter FROM collections ORDER BY name COLLATE NOCASE;";
        using var r = cmd.ExecuteReader();
        var list = new List<SmartCollection>();
        while (r.Read())
        {
            list.Add(new SmartCollection(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt32(3) != 0, r.GetInt32(4),
                DateTimeOffset.Parse(r.GetString(5), CultureInfo.InvariantCulture))
            {
                Locations = r.IsDBNull(6) ? null : Locations.LocationFilter.Deserialize(r.GetString(6)),
                Technical = r.IsDBNull(7) ? null : TechnicalFilter.Deserialize(r.GetString(7)),
            });
        }
        return list;
    }

    /// <summary>
    /// Enregistre une collection. Un nom déjà pris (sans tenir compte de la casse) remplace la recherche de cette collection.
    /// <paramref name="locations"/> : filtre « Emplacements » de la recherche (null : tous les emplacements).
    /// </summary>
    public long SaveCollection(string name, string query, bool naturalLanguage, int precision, Locations.LocationFilter? locations = null,
        TechnicalFilter? technical = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Nom de collection vide.", nameof(name));
        query = Core.Search.Filters.FilterQuery.Neutralize(query); // 2.7 : requête de filtres enregistrée sans dépendre de la langue
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO collections(name, query, natural, precision, created_utc, locations, tech_filter)
            VALUES ($name, $query, $natural, $precision, $now, $locations, $tech)
            ON CONFLICT(name) DO UPDATE SET query = excluded.query, natural = excluded.natural, precision = excluded.precision,
                locations = excluded.locations, tech_filter = excluded.tech_filter
            RETURNING id;
            """;
        cmd.Parameters.AddWithValue("$locations", (object?)locations?.Serialize() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$tech", (object?)technical?.Serialize() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$name", name.Trim());
        cmd.Parameters.AddWithValue("$query", query.Trim());
        cmd.Parameters.AddWithValue("$natural", naturalLanguage ? 1 : 0);
        cmd.Parameters.AddWithValue("$precision", Math.Clamp(precision, 0, 4));
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public void RenameCollection(long id, string name) =>
        Execute("UPDATE collections SET name = $name WHERE id = $id;", null, ("$id", id), ("$name", name.Trim()));

    /// <summary>Supprime la collection (la recherche enregistrée), jamais ses photos.</summary>
    public void DeleteCollection(long id) => Execute("DELETE FROM collections WHERE id = $id;", null, ("$id", id));

    /// <summary>Repère de la dernière écriture d'une fiche (updated_utc), pour détecter une modification concurrente.</summary>
    public string? GetUpdatedStamp(long id)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT updated_utc FROM photos WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteScalar() as string;
    }

    /// <summary>
    /// Enregistre une description rédigée par l'IA, sans toucher aux autres champs. Rien n'est écrit si la fiche
    /// a changé depuis <paramref name="expectedStamp"/> (l'utilisateur l'a modifiée pendant que le modèle répondait),
    /// ni si elle est modifiée à la main et que <paramref name="overwriteUserEdited"/> est faux.
    /// </summary>
    /// <returns>Vrai si la description a été enregistrée.</returns>
    public bool SetAiDescription(long id, string description, string language, string model, string prompt,
        string? expectedStamp, bool overwriteUserEdited = false, string? historyBatch = null)
    {
        // 2.10 : la ligne « NATURE: » demandée au modèle n'est pas gardée dans la description ; elle devient un indice.
        var (text, nature) = Nature.NatureAnswer.Split(description);
        description = text;
        var now = Iso(DateTimeOffset.UtcNow);
        using var tx = _connection.BeginTransaction();
        // 2.13 : la description remplacée est gardée (même horodatage que la nouvelle, pour RevertBatch).
        if (historyBatch is not null) KeepDescription(id, now, historyBatch, tx);
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE photos SET description = $desc, description_language = $lang, description_model = $model,
                description_prompt = $prompt, described_utc = $now, status = $status, updated_utc = $now
            WHERE id = $id
              AND ($stamp IS NULL OR updated_utc = $stamp)
              AND (user_edited = 0 OR $overwrite = 1);
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$desc", description);
        cmd.Parameters.AddWithValue("$lang", language);
        cmd.Parameters.AddWithValue("$model", model);
        cmd.Parameters.AddWithValue("$prompt", prompt);
        cmd.Parameters.AddWithValue("$status", (int)PhotoStatus.Described);
        cmd.Parameters.AddWithValue("$stamp", (object?)expectedStamp ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$overwrite", overwriteUserEdited ? 1 : 0);
        cmd.Parameters.AddWithValue("$now", now);
        if (cmd.ExecuteNonQuery() != 1) return false; // rien n'est écrit, l'historique non plus
        if (historyBatch is not null) TrimVersions("description_history", id, tx);
        tx.Commit();
        if (nature is { } n) SetAiNature(id, n, model);
        return true;
    }

    /// <summary>Photos dont le nom de fichier correspond (casse ignorée), ex. « IMG3456.jpg ».</summary>
    public IReadOnlyList<PhotoRecord> FindByFileName(string fileName)
    {
        var name = Path.GetFileName(fileName.Replace('\\', '/')).ToLowerInvariant();
        var escaped = name.Replace("!", "!!", StringComparison.Ordinal)
            .Replace("%", "!%", StringComparison.Ordinal)
            .Replace("_", "!_", StringComparison.Ordinal);
        return QueryPhotos(
            "WHERE lower(path) LIKE $a ESCAPE '!' OR lower(path) LIKE $b ESCAPE '!' ORDER BY path",
            ("$a", "%/" + escaped), ("$b", "%\\" + escaped));
    }

    /// <summary>
    /// Enregistre les champs modifiés à la main par l'utilisateur et marque la fiche comme modifiée,
    /// pour qu'une réindexation ne les écrase pas.
    /// </summary>
    public void UpdateByUser(long id, string? description, DateTimeOffset? takenAt, string? cameraModel,
        double? latitude, double? longitude, ColorMode colorMode)
    {
        Execute("""
            UPDATE photos SET description = $desc, taken_at = $taken, camera_model = $camera,
                latitude = $lat, longitude = $lon, color_mode = $color, user_edited = 1,
                status = CASE WHEN $desc IS NOT NULL AND $desc <> '' THEN 2 ELSE status END,
                updated_utc = $now
            WHERE id = $id;
            """, null,
            ("$id", id),
            ("$desc", (object?)description ?? DBNull.Value),
            ("$taken", (object?)takenAt?.ToString("O", CultureInfo.InvariantCulture) ?? DBNull.Value),
            ("$camera", (object?)cameraModel ?? DBNull.Value),
            ("$lat", (object?)latitude ?? DBNull.Value),
            ("$lon", (object?)longitude ?? DBNull.Value),
            ("$color", (int)colorMode),
            ("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Supprime des photos de l'index, avec leurs métadonnées, réponses du chat et liens Lightroom.
    /// Les fichiers photo eux-mêmes ne sont jamais touchés. Renvoie le nombre de photos supprimées.
    /// </summary>
    public int DeletePhotos(IEnumerable<long> ids)
    {
        using var tx = _connection.BeginTransaction();
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM photos WHERE id = $id;";
        var p = cmd.Parameters.Add("$id", SqliteType.Integer);
        var count = 0;
        foreach (var id in ids.Distinct())
        {
            p.Value = id;
            count += cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return count;
    }

    /// <summary>Ajoute des fichiers à la liste « ne plus indexer ».</summary>
    public void AddExclusions(IEnumerable<string> paths)
    {
        using var tx = _connection.BeginTransaction();
        foreach (var path in paths)
        {
            Execute("INSERT OR IGNORE INTO exclusions (path, added_utc) VALUES ($p, $now);", tx,
                ("$p", path), ("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)));
        }
        tx.Commit();
    }

    /// <summary>Retire des fichiers de la liste « ne plus indexer » : ils seront de nouveau indexés.</summary>
    public void RemoveExclusions(IEnumerable<string> paths)
    {
        using var tx = _connection.BeginTransaction();
        foreach (var path in paths)
        {
            Execute("DELETE FROM exclusions WHERE path = $p;", tx, ("$p", path));
        }
        tx.Commit();
    }

    /// <summary>Fichiers à ne plus indexer, triés par chemin.</summary>
    public IReadOnlyList<string> GetExclusions()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT path FROM exclusions ORDER BY path;";
        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    }

    /// <summary>Enregistre le résultat de l'analyse couleur sans toucher au reste de la fiche.</summary>
    public void SetColorMode(long id, ColorMode mode) =>
        Execute("UPDATE photos SET color_mode = $c WHERE id = $id;", null, ("$id", id), ("$c", (int)mode));

    public long AddAnnotation(long photoId, string title, string prompt, string content, string? model)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO annotations (photo_id, title, prompt, content, model, created_utc)
            VALUES ($p, $t, $q, $c, $m, $now) RETURNING id;
            """;
        cmd.Parameters.AddWithValue("$p", photoId);
        cmd.Parameters.AddWithValue("$t", title);
        cmd.Parameters.AddWithValue("$q", prompt);
        cmd.Parameters.AddWithValue("$c", content);
        cmd.Parameters.AddWithValue("$m", (object?)model ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public void UpdateAnnotation(long id, string title, string content) =>
        Execute("UPDATE annotations SET title = $t, content = $c WHERE id = $id;", null, ("$id", id), ("$t", title), ("$c", content));

    public void DeleteAnnotation(long id) => Execute("DELETE FROM annotations WHERE id = $id;", null, ("$id", id));

    public IReadOnlyList<Annotation> GetAnnotations(long photoId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT id, photo_id, title, prompt, content, model, created_utc FROM annotations WHERE photo_id = $p ORDER BY id;";
        cmd.Parameters.AddWithValue("$p", photoId);
        using var r = cmd.ExecuteReader();
        var list = new List<Annotation>();
        while (r.Read())
        {
            list.Add(new Annotation(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5), DateTimeOffset.Parse(r.GetString(6), CultureInfo.InvariantCulture)));
        }
        return list;
    }

    public PhotoRecord? GetByPath(string path) => QueryPhotos("WHERE path = $p", ("$p", path)).FirstOrDefault();

    /// <summary>
    /// Comme <see cref="GetByPath"/>, mais sans tenir compte de la casse (ASCII) quand le système de fichiers l'ignore
    /// (Windows, macOS) : le même fichier, vu sous un chemin écrit autrement, garde sa fiche au lieu d'en recevoir une seconde.
    /// </summary>
    public PhotoRecord? FindByPath(string path, bool ignoreCase)
    {
        if (GetByPath(path) is { } exact) return exact;
        return ignoreCase
            ? QueryPhotos("WHERE path = $p COLLATE NOCASE ORDER BY id LIMIT 1", ("$p", path)).FirstOrDefault()
            : null;
    }

    /// <summary>Le système de fichiers ignore la casse des noms (Windows, macOS par défaut).</summary>
    public static bool CaseInsensitiveFileSystem => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    /// <summary>Plusieurs fiches d'un coup (l'ordre n'est pas garanti ; les identifiants inconnus sont ignorés).</summary>
    public IReadOnlyList<PhotoRecord> GetByIds(IReadOnlyList<long> ids)
    {
        var result = new List<PhotoRecord>(ids.Count);
        foreach (var chunk in ids.Distinct().Chunk(500))
            result.AddRange(QueryPhotos($"WHERE id IN ({string.Join(",", chunk.Select(i => i.ToString(CultureInfo.InvariantCulture)))})"));
        return result;
    }

    /// <summary>Une photo déjà décrite qui a la même empreinte (photo déplacée ou dupliquée).</summary>
    public PhotoRecord? FindDescribedBySha256(string sha256) =>
        QueryPhotos("WHERE sha256 = $s AND status = 2 LIMIT 1", ("$s", sha256)).FirstOrDefault();

    public void ReplaceMetadata(long photoId, IEnumerable<MetadataEntry> entries)
    {
        var list = entries as IReadOnlyList<MetadataEntry> ?? entries.ToList();
        using var tx = _connection.BeginTransaction();
        Execute("DELETE FROM metadata WHERE photo_id = $id;", tx, ("$id", photoId));
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO metadata (photo_id, directory, tag, value) VALUES ($id, $d, $t, $v);";
        var pId = cmd.Parameters.Add("$id", SqliteType.Integer);
        var pD = cmd.Parameters.Add("$d", SqliteType.Text);
        var pT = cmd.Parameters.Add("$t", SqliteType.Text);
        var pV = cmd.Parameters.Add("$v", SqliteType.Text);
        foreach (var e in list)
        {
            pId.Value = photoId;
            pD.Value = e.Directory;
            pT.Value = e.Tag;
            pV.Value = (object?)e.Value ?? DBNull.Value;
            cmd.ExecuteNonQuery();
        }
        UpsertTech(photoId, TechnicalInfo.FromEntries(list), tx);
        tx.Commit();
    }

    public IReadOnlyList<MetadataEntry> GetMetadata(long photoId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT directory, tag, value FROM metadata WHERE photo_id = $id ORDER BY rowid;";
        cmd.Parameters.AddWithValue("$id", photoId);
        using var r = cmd.ExecuteReader();
        var list = new List<MetadataEntry>();
        while (r.Read())
        {
            list.Add(new MetadataEntry(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)));
        }
        return list;
    }

    public void ReplaceLightroomRefs(long photoId, IEnumerable<LightroomReference> refs)
    {
        // 2.10.11 : rien à écrire si les liens n'ont pas changé. Pour une photo inchangée, la passe rapide réécrivait ses
        // liens à chaque fois : des milliers d'écritures par minute sur plusieurs fils, si serrées qu'un fil pouvait
        // attendre la base plus de 30 s plusieurs fois de suite (« database is locked » en rafale).
        var wanted = refs.Distinct().ToList();
        var current = GetLightroomRefs(photoId);
        if (current.Count == wanted.Count && current.ToHashSet().SetEquals(wanted)) return;
        using var tx = _connection.BeginTransaction();
        Execute("DELETE FROM lightroom_refs WHERE photo_id = $id;", tx, ("$id", photoId));
        foreach (var r in wanted)
        {
            Execute("""
                INSERT OR IGNORE INTO lightroom_refs (photo_id, catalog_path, lr_file_id, lr_path, match_kind)
                VALUES ($id, $c, $f, $p, $m);
                """, tx, ("$id", photoId), ("$c", r.CatalogPath), ("$f", r.LightroomFileId), ("$p", r.FilePath), ("$m", (int)r.Match));
        }
        tx.Commit();
    }

    public IReadOnlyList<LightroomReference> GetLightroomRefs(long photoId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT catalog_path, lr_path, lr_file_id, match_kind FROM lightroom_refs WHERE photo_id = $id ORDER BY match_kind, catalog_path;";
        cmd.Parameters.AddWithValue("$id", photoId);
        using var r = cmd.ExecuteReader();
        var list = new List<LightroomReference>();
        while (r.Read())
        {
            list.Add(new LightroomReference(r.GetString(0), r.GetString(1), r.GetInt64(2)) { Match = (LightroomMatch)r.GetInt32(3) });
        }
        return list;
    }

    /// <summary>Recherche plein texte dans les descriptions et les chemins (syntaxe FTS5, accents ignorés).</summary>
    /// <summary>Nombre maximal de photos affichées par la recherche classique.</summary>
    public const int SearchLimit = 2000;

    /// <summary>
    /// Recherche classique, pensée pour la saisie en temps réel. Chaque mot saisi doit se retrouver dans la photo :
    /// n'importe où dans le chemin, le nom de fichier ou l'appareil (« 3548 » trouve _DSF3548.RAF), ou en début de mot
    /// dans la description (mots-clés compris), les éléments visibles et les réponses du chat (« eglis » trouve « église »).
    /// Sans tenir compte des accents ni de la casse. Les plus récemment indexées d'abord. Champ vide : toute la base.
    /// </summary>
    public IReadOnlyList<PhotoRecord> Search(string query, int limit = SearchLimit, Locations.LocationScope? scope = null,
        TechnicalFilter? tech = null)
    {
        var (where, parameters) = SearchCondition(query, scope: scope, tech: tech);
        return QueryPhotos($"{where} ORDER BY id DESC LIMIT {limit}", parameters);
    }

    /// <summary>Nombre total de photos qui correspondent à la recherche classique (sans la limite d'affichage).</summary>
    public int CountSearch(string query, Locations.LocationScope? scope = null, TechnicalFilter? tech = null)
    {
        var (where, parameters) = SearchCondition(query, scope: scope, tech: tech);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = $"SELECT count(*) FROM photos {where};";
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static (string Where, (string Name, object Value)[] Parameters) SearchCondition(string? query, long? id = null,
        Locations.LocationScope? scope = null, TechnicalFilter? tech = null)
    {
        var conditions = new List<string>();
        var parameters = new List<(string Name, object Value)>();
        // 2.6 : critères techniques du panneau, et ceux écrits dans la saisie (« 85 mm », « f/1.8 », « ISO 3200 »).
        var (inline, rest) = TechnicalFilter.Extract(query);
        query = rest;
        if ((tech ?? TechnicalFilter.None).Merge(inline).ToSql(parameters) is { } techCondition)
        {
            conditions.Add(techCondition);
        }
        if (id is not null)
        {
            conditions.Add("id = $id");
            parameters.Add(("$id", id.Value));
        }
        if (scope is not null && scope.ToSql(parameters) is { } locationCondition)
        {
            conditions.Add(locationCondition);
        }
        var words = (query ?? string.Empty).Split((char[])[' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            var folded = Fold(words[i]);
            var like = "%" + folded.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
            parameters.Add(($"$l{i}", like));
            // Mots-clés du thésaurus : en début de mot, avec leurs sous-mots-clés (« Suisse » trouve les photos « Lavaux »).
            var prefix = like[1..];
            parameters.Add(($"$k{i}", prefix));
            parameters.Add(($"$w{i}", "% " + prefix));
            var condition = $"""
                pdv_fold(path) LIKE $l{i} ESCAPE '\' OR pdv_fold(coalesce(camera_model, '')) LIKE $l{i} ESCAPE '\'
                 OR id IN (SELECT f.photo_id FROM faces f JOIN persons pe ON pe.id = f.person_id
                           WHERE pdv_fold(pe.name) LIKE $l{i} ESCAPE '\')
                 OR id IN (WITH RECURSIVE kw(id) AS (
                               SELECT id FROM keywords WHERE pdv_fold(name) LIKE $k{i} ESCAPE '\' OR pdv_fold(name) LIKE $w{i} ESCAPE '\'
                               UNION SELECT k.id FROM keywords k JOIN kw ON k.parent_id = kw.id)
                           SELECT pk.photo_id FROM photo_keywords pk WHERE pk.keyword_id IN kw)
                """;
            // Plein texte seulement si le mot contient une lettre ou un chiffre (« - » seul ferait une requête FTS5 invalide).
            if (words[i].Any(char.IsLetterOrDigit))
            {
                parameters.Add(($"$f{i}", ToFtsQuery(words[i])));
                condition += $"""
                     OR id IN (SELECT rowid FROM photos_fts WHERE photos_fts MATCH $f{i})
                     OR id IN (SELECT a.photo_id FROM annotations_fts JOIN annotations a ON a.id = annotations_fts.rowid
                               WHERE annotations_fts MATCH $f{i})
                     OR id IN (SELECT t.photo_id FROM description_translations t WHERE pdv_fold(t.text) LIKE $l{i} ESCAPE '\')
                    """;
            }
            conditions.Add("(" + condition + ")");
        }
        return (conditions.Count == 0 ? string.Empty : "WHERE " + string.Join(" AND ", conditions), parameters.ToArray());
    }

    /// <summary>Minuscules sans accents (« Été » → « ete »).</summary>
    internal static string Fold(string? text) => FoldText(text);

    /// <summary>Minuscules sans accents, utilisable hors de la base.</summary>
    public static string FoldText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var sb = new System.Text.StringBuilder(text.Length);
        foreach (var c in text.Normalize(System.Text.NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString().Normalize(System.Text.NormalizationForm.FormC);
    }

    /// <summary>
    /// Recherche par mots-clés pour la recherche en langage naturel. Un seul mot suffit (OU) ; chaque mot est
    /// cherché sous ses formes accordées (« nu » trouve « nue », pas « nuit ») ; les mots vides sont ignorés.
    /// Avec <paramref name="nearOnly"/>, seules les fiches où les mots se suivent (« femme nue ») sont gardées.
    /// Les meilleures correspondances (BM25) d'abord.
    /// </summary>
    /// <summary>
    /// Recherche par critères : chaque photo reçoit le nombre de critères de la question qu'elle remplit
    /// (voir <see cref="FrenchLexicon.Concepts"/>). Classement : d'abord le nombre de critères, puis BM25.
    /// </summary>
    public (IReadOnlyList<(long Id, int Covered)> Hits, int Concepts) KeywordCoverage(string query, int limit = 100)
    {
        var concepts = FrenchLexicon.Concepts(query);
        if (concepts.Count == 0)
        {
            return ([], 0);
        }
        var covered = new Dictionary<long, int>();
        foreach (var concept in concepts)
        {
            foreach (var id in MatchIds(OrQuery(concept), limit: 5000))
            {
                covered[id] = covered.GetValueOrDefault(id) + 1;
            }
        }
        var bm25Order = MatchIds(OrQuery(concepts.SelectMany(c => c)), limit: 5000)
            .Select((id, rank) => (id, rank)).ToDictionary(p => p.id, p => p.rank);
        var hits = covered
            .OrderByDescending(p => p.Value)
            .ThenBy(p => bm25Order.GetValueOrDefault(p.Key, int.MaxValue))
            .Take(limit)
            .Select(p => (p.Key, p.Value))
            .ToList();
        return (hits, concepts.Count);
    }

    private static string OrQuery(IEnumerable<string> terms)
    {
        static string Quote(string w) => "\"" + w.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        return string.Join(" OR ", terms
            .Select(t => t.Replace('-', ' '))
            .Select(t => t.Contains(' ', StringComparison.Ordinal) ? Quote(t) : Quote(t))
            .Distinct());
    }

    private List<long> MatchIds(string fts, int limit)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = $"""
            SELECT photo_id FROM (
                SELECT rowid AS photo_id, bm25(photos_fts) AS score FROM photos_fts WHERE photos_fts MATCH $q
                UNION ALL
                SELECT a.photo_id, bm25(annotations_fts) FROM annotations_fts JOIN annotations a ON a.id = annotations_fts.rowid
                WHERE annotations_fts MATCH $q)
            GROUP BY photo_id ORDER BY min(score) LIMIT {limit};
            """;
        cmd.Parameters.AddWithValue("$q", fts);
        using var r = cmd.ExecuteReader();
        var ids = new List<long>();
        while (r.Read())
        {
            ids.Add(r.GetInt64(0));
        }
        return ids;
    }

    public IReadOnlyList<long> KeywordRanking(string query, int limit = 100, bool nearOnly = false)
    {
        string fts;
        static string Quote(string w) => "\"" + w.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        if (nearOnly)
        {
            var words = FrenchStopWords.Significant(query);
            if (words.Count < 2)
            {
                return [];
            }
            fts = NearQuery(words);
        }
        else
        {
            // Expressions entières (« gros plan »), mots restants sous leurs formes accordées, synonymes (« visage » → « portrait »).
            var (expressions, words, synonyms) = FrenchLexicon.Terms(query);
            var terms = expressions.Select(e => Quote(e.Replace('-', ' ')))
                .Concat(words.SelectMany(FrenchStopWords.Forms).Select(Quote))
                .Concat(synonyms.Select(x => x.Contains(' ', StringComparison.Ordinal) ? Quote(x) : Quote(x) + "*"))
                .Distinct()
                .ToList();
            if (terms.Count == 0)
            {
                return [];
            }
            fts = string.Join(" OR ", terms);
        }

        using var cmd = _connection.CreateCommand();
        cmd.CommandText = $"""
            SELECT photo_id FROM (
                SELECT rowid AS photo_id, bm25(photos_fts) AS score FROM photos_fts WHERE photos_fts MATCH $q
                UNION ALL
                SELECT a.photo_id, bm25(annotations_fts) FROM annotations_fts JOIN annotations a ON a.id = annotations_fts.rowid
                WHERE annotations_fts MATCH $q)
            GROUP BY photo_id ORDER BY min(score) LIMIT {limit};
            """;
        cmd.Parameters.AddWithValue("$q", fts);
        using var r = cmd.ExecuteReader();
        var ids = new List<long>();
        while (r.Read())
        {
            ids.Add(r.GetInt64(0));
        }
        return ids;
    }

    /// <summary>
    /// Requête FTS5 « mots consécutifs ». NEAR n'accepte pas de OU interne : on combine les formes accordées
    /// des mots courts (« nu » : nu, nue, nus… mais pas « nuit ») ; les mots longs prennent leur racine + préfixe.
    /// </summary>
    private static string NearQuery(IReadOnlyList<string> words)
    {
        static string Quote(string w) => "\"" + w.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        var choices = words.Select(w =>
        {
            var stem = FrenchStopWords.Stem(w);
            return stem.Length >= 5 ? (IReadOnlyList<string>)[Quote(stem) + "*"] : FrenchStopWords.Forms(w).Select(Quote).ToList();
        }).ToList();

        IEnumerable<IReadOnlyList<string>> combos = [[]];
        foreach (var options in choices)
        {
            combos = combos.SelectMany(c => options.Select(o => (IReadOnlyList<string>)[.. c, o]));
        }
        var groups = combos.Take(64).Select(c => $"NEAR({string.Join(' ', c)}, {words.Count - 1})");
        return string.Join(" OR ", groups);
    }

    /// <summary>Enregistre l'embedding (normalisé) d'une photo pour un modèle donné.</summary>
    public void UpsertEmbedding(long photoId, string model, string textHash, float[] vector, float[]? keywordsVector = null,
        float[]? subjectVector = null) =>
        Execute("""
            INSERT INTO embeddings (photo_id, model, text_hash, vector, keywords_vector, subject_vector, updated_utc)
            VALUES ($id, $m, $h, $v, $k, $s, $now)
            ON CONFLICT(photo_id) DO UPDATE SET model = excluded.model, text_hash = excluded.text_hash,
                vector = excluded.vector, keywords_vector = excluded.keywords_vector, subject_vector = excluded.subject_vector,
                updated_utc = excluded.updated_utc;
            """, null,
            ("$id", photoId), ("$m", model), ("$h", textHash), ("$v", VectorMath.ToBytes(vector)),
            ("$k", keywordsVector is null ? DBNull.Value : VectorMath.ToBytes(keywordsVector)),
            ("$s", subjectVector is null ? DBNull.Value : VectorMath.ToBytes(subjectVector)),
            ("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)));

    /// <summary>Embeddings calculés avec ce modèle : texte entier, mots-clés et sujet principal.</summary>
    public IReadOnlyList<(long PhotoId, float[] Vector, float[]? KeywordsVector, float[]? SubjectVector)> GetEmbeddings(string model)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT photo_id, vector, keywords_vector, subject_vector FROM embeddings WHERE model = $m;";
        cmd.Parameters.AddWithValue("$m", model);
        using var r = cmd.ExecuteReader();
        var list = new List<(long, float[], float[]?, float[]?)>();
        while (r.Read())
        {
            list.Add((r.GetInt64(0), VectorMath.FromBytes((byte[])r[1]),
                r.IsDBNull(2) ? null : VectorMath.FromBytes((byte[])r[2]),
                r.IsDBNull(3) ? null : VectorMath.FromBytes((byte[])r[3])));
        }
        return list;
    }

    /// <summary>Empreinte du texte de chaque embedding existant (tous modèles confondus).</summary>
    public Dictionary<long, string> GetEmbeddingHashes()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT photo_id, text_hash FROM embeddings;";
        using var r = cmd.ExecuteReader();
        var map = new Dictionary<long, string>();
        while (r.Read())
        {
            map[r.GetInt64(0)] = r.GetString(1);
        }
        return map;
    }

    /// <summary>Texte cherchable (description et réponses du chat) de quelques photos, pour vérifier les critères d'une recherche.</summary>
    public IReadOnlyDictionary<long, string> GetSearchText(IEnumerable<long> photoIds)
    {
        var ids = photoIds.Distinct().ToList();
        var texts = new Dictionary<long, System.Text.StringBuilder>();
        if (ids.Count == 0)
        {
            return new Dictionary<long, string>();
        }
        var list = string.Join(',', ids.Select(i => i.ToString(CultureInfo.InvariantCulture)));
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = $"SELECT id, coalesce(description, ''), elements FROM photos WHERE id IN ({list});";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                texts[r.GetInt64(0)] = new System.Text.StringBuilder(
                    WithElements(r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)) ?? string.Empty);
            }
        }
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = $"SELECT photo_id, content FROM annotations WHERE photo_id IN ({list}) ORDER BY id;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (texts.TryGetValue(r.GetInt64(0), out var sb))
                {
                    sb.Append("\n\n").Append(r.GetString(1));
                }
            }
        }
        return texts.ToDictionary(p => p.Key, p => p.Value.ToString());
    }

    private static string? WithElements(string? description, string? elements) =>
        elements is null ? description
            : SemanticText.WithElements(description, Content.PhotoElements.Parse(elements).SelectMany(g => g.Items));

    /// <summary>Description (suivie des éléments visibles) et réponses du chat de chaque photo qui en a, pour calculer les embeddings.</summary>
    public IReadOnlyList<(long PhotoId, string? Description, IReadOnlyList<Annotation> Annotations)> GetSearchableTexts()
    {
        var annotations = new Dictionary<long, List<Annotation>>();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = "SELECT id, photo_id, title, prompt, content, model, created_utc FROM annotations ORDER BY id;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var a = new Annotation(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4),
                    r.IsDBNull(5) ? null : r.GetString(5), DateTimeOffset.Parse(r.GetString(6), CultureInfo.InvariantCulture));
                if (!annotations.TryGetValue(a.PhotoId, out var list))
                {
                    annotations[a.PhotoId] = list = [];
                }
                list.Add(a);
            }
        }

        var result = new List<(long, string?, IReadOnlyList<Annotation>)>();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = "SELECT id, description, elements FROM photos ORDER BY id;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetInt64(0);
                var description = WithElements(r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2));
                var notes = annotations.TryGetValue(id, out var l) ? l : (IReadOnlyList<Annotation>)[];
                if (!string.IsNullOrWhiteSpace(description) || notes.Count > 0)
                {
                    result.Add((id, description, notes));
                }
            }
        }
        return result;
    }

    /// <summary>Vrai si la photo fait partie des résultats de la recherche classique (toujours vrai pour une recherche vide).</summary>
    public bool Matches(long id, string query, Locations.LocationScope? scope = null, TechnicalFilter? tech = null)
    {
        var (where, parameters) = SearchCondition(query, id, scope, tech);
        return QueryPhotos(where, parameters).Count > 0;
    }

    /// <summary>Transforme une saisie libre en requête FTS5 sûre : chaque mot devient un préfixe entre guillemets.</summary>
    internal static string ToFtsQuery(string input) =>
        string.Join(' ', input.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(w => "\"" + w.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"*"));

    private List<PhotoRecord> QueryPhotos(string where, params (string Name, object Value)[] parameters)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = $"""
            SELECT id, path, sha256, size_bytes, modified_utc, taken_at, camera_model, latitude, longitude,
                   description, description_language, description_model, status, user_edited, color_mode,
                   description_prompt, described_utc, indexed_utc
            FROM photos {where};
            """;
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value);
        }

        using var r = cmd.ExecuteReader();
        var list = new List<PhotoRecord>();
        while (r.Read())
        {
            list.Add(new PhotoRecord
            {
                Id = r.GetInt64(0),
                Path = r.GetString(1),
                Sha256 = r.GetString(2),
                SizeBytes = r.GetInt64(3),
                ModifiedUtc = DateTimeOffset.Parse(r.GetString(4), CultureInfo.InvariantCulture),
                TakenAt = r.IsDBNull(5) ? null : DateTimeOffset.Parse(r.GetString(5), CultureInfo.InvariantCulture),
                CameraModel = r.IsDBNull(6) ? null : r.GetString(6),
                Latitude = r.IsDBNull(7) ? null : r.GetDouble(7),
                Longitude = r.IsDBNull(8) ? null : r.GetDouble(8),
                Description = r.IsDBNull(9) ? null : r.GetString(9),
                DescriptionLanguage = r.IsDBNull(10) ? null : r.GetString(10),
                DescriptionModel = r.IsDBNull(11) ? null : r.GetString(11),
                Status = (PhotoStatus)r.GetInt32(12),
                UserEdited = r.GetInt32(13) != 0,
                ColorMode = (ColorMode)r.GetInt32(14),
                DescriptionPrompt = r.IsDBNull(15) ? null : r.GetString(15),
                DescribedUtc = r.IsDBNull(16) ? null : DateTimeOffset.Parse(r.GetString(16), CultureInfo.InvariantCulture),
                IndexedUtc = r.IsDBNull(17) ? null : DateTimeOffset.Parse(r.GetString(17), CultureInfo.InvariantCulture),
            });
        }
        return list;
    }

    private void Execute(string sql, SqliteTransaction? tx = null, params (string Name, object Value)[] parameters)
    {
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value);
        }
        cmd.ExecuteNonQuery();
    }

    private object? Scalar(string sql)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    public void Dispose() => _connection.Dispose();

    /// <summary>
    /// À la fermeture de l'application : ferme toutes les connexions gardées en réserve, reporte le journal WAL
    /// dans la base et le vide, pour laisser un fichier propre (sans gros « -wal ») même après une tâche de fond.
    /// </summary>
    public static void CloseAll(string databasePath)
    {
        SqliteConnection.ClearAllPools();
        if (!File.Exists(databasePath)) return;
        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadWrite,
                Pooling = false,
            }.ToString());
            connection.Open();
            using var check = connection.CreateCommand();
            check.CommandText = "PRAGMA application_id;";
            // Seulement une base PhotoDeepView : on ne touche à aucun autre fichier SQLite.
            if (Convert.ToInt64(check.ExecuteScalar(), CultureInfo.InvariantCulture) != ApplicationId) return;
            // 2.10.8 : une lecture encore en cours (tâche de fond qui se termine) faisait échouer le point de contrôle sans
            // erreur, et le journal restait à côté de la base. On laisse SQLite attendre les lecteurs, puis on réessaie.
            using var wait = connection.CreateCommand();
            wait.CommandText = "PRAGMA busy_timeout = 5000;";
            wait.ExecuteNonQuery();
            for (var attempt = 0; attempt < 5; attempt++)
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                using var r = cmd.ExecuteReader();
                if (r.Read() && r.GetInt32(0) == 0) break; // 0 : journal recopié et vidé
                SqliteConnection.ClearAllPools();
                Thread.Sleep(500);
            }
        }
        catch (SqliteException)
        {
            // Base occupée ou illisible : SQLite reprendra le journal à la prochaine ouverture.
        }
        finally
        {
            SqliteConnection.ClearAllPools();
        }
    }
}

/// <summary>La base a été créée ou mise à jour par une version plus récente de PhotoDeepView.</summary>
public sealed class NewerDatabaseException(int fileVersion) : IOException(
    L.F("Cette base vient d'une version plus récente de PhotoDeepView (format {0} ; cette version lit jusqu'au format {1}). Elle n'a pas été ouverte ni modifiée. Mettez PhotoDeepView à jour (Aide › Rechercher une mise à jour).",
        fileVersion, PhotoDatabase.SchemaVersion))
{
    public int FileVersion { get; } = fileVersion;
}
