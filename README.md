# SWMS.Integration

Kopplung der SWMS-ERP-Module (CRM, INV/OrderTrack, später EFR, DMS, Drittanbieter) über **NATS JetStream**,
ohne gemeinsame Datenbank. Jedes Modul behält seine Daten; Änderungen laufen als Ereignisse über den Bus,
der aktuelle Stand aller Geschäftsobjekte liegt im **Unified Namespace** (KV-Bucket `uns`).

| Projekt | Inhalt | Abhängigkeiten |
|---|---|---|
| `src/Swms.Integration.Contracts` | DTOs (`CustomerV1`, `ContactV1`, `ProductV1`, `QuotationAcceptedV1`, `SalesOrderV1`), `EntityChangeV1`, Subjects, CloudEvents-Header, JSON-Konventionen | keine (auch für Drittanbieter) |
| `src/Swms.Integration` | Änderungserkennung, „letzte Änderung gewinnt“ je Feld, Löschmarker, UNS-Merge, Outbox-Publisher, Inbox-Consumer, NATS-Anbindung | NATS.Net 2.7.2 (wie DMS), keine DevExpress-Abhängigkeit |
| `tests/Swms.Integration.Tests` | Unit-Tests; Integrationstests gegen echten NATS mit `SWMS_NATS_URL` | |

## Namensraum

```
evt.v1.<enterprise>.<domain>.<entity>.<id>.<event>   Ereignisse        Stream EVENTS   (90 Tage, Deduplizierung 2 h)
snap.v1.<enterprise>.<domain>.<entity>.<id>.<system> Snapshots        Stream SNAPSHOT (Erstabgleich, letzter je System)
dlq.v1.<consumer>                                    nicht verarbeitbar Stream DLQ
KV uns: v1.<enterprise>.<domain>.<entity>.<id>       aktueller Zustand (UnsDocument, History 5)
```

Domänen/Entitäten: `party.customer`, `party.contact`, `catalog.product`, `sales.quotation`, `sales.order`,
`billing.invoice`. Ids sind GUIDs im Format `N` (32 Hex-Zeichen). Header nach CloudEvents 1.0 (binary mode):
`ce-id` (= `Nats-Msg-Id`), `ce-type` (`swms.party.customer.changed.v1`), `ce-source` (`/swms/crm`), `ce-time`,
`ce-subject`.

## Stammdaten: in jedem System änderbar

- Beim Speichern bildet das Modul das Objekt mit einer `SyncFieldMap<TEntity>` auf kanonische Felder ab;
  `SyncEngine.Detect` vergleicht mit den Stempeln (`SyncState`: Hash, Zeit, Quelle je Feld) und liefert den Patch.
  `IntegrationMessages.Changes` macht daraus eine Outbox-Nachricht (gleiche Transaktion wie die Änderung).
- Empfang: `SyncEngine.Apply` übernimmt nur Felder, die das Modul kennt und die neuer sind als der lokale Stand
  (Gleichstand: Quelle ordinal). Gestempelt wird der zurückgelesene Wert, daher kein Echo.
- Leere Strings und `null` sind gleich, Zahlen ohne nachgestellte Nullen.
- Mediator (`FieldMediator`): Felder, die dieselbe Tatsache in zwei Formen tragen, gehen immer zusammen auf den Bus.
  Beim Kunden sind das das Land als ISO-Code (`country`, `DE`) und als deutscher Name (`countryName`, `Deutschland`).
  - Ein System bildet nur die Form ab, die es speichert: INV `country`, CRM `countryName`.
  - Die andere Form ergänzt die Bibliothek beim Lesen (`SyncFieldMap` mit Entitätstyp) und beim Empfang
    (`SyncEngine.Apply`), mit derselben Zeit und Quelle. Drittsysteme dürfen also eine der beiden Formen schicken.
  - Widersprechen sich beide, gewinnt der Code.
- Löschen ist ein Tombstone (`deleted`); spätere Änderungen werden ignoriert, nur `restored` holt das Objekt
  zurück. `erased` (DSGVO) überträgt anonymisierte Felder und löscht die Historie im UNS.

## In eine Anwendung einbinden

```csharp
services.AddSwmsIntegration(configuration);              // Section "Integration"
services.AddScoped<IOutboxStore, MyOutboxStore>();       // Outbox-Tabelle der Anwendung
services.AddScoped<IInboxHandler, MyInboxHandler>();     // idempotent: Inbox-Eintrag + Änderung in einer Transaktion
services.AddIntegrationConsumer(new ConsumerDefinition("inv-customers", Subjects.EventsStream,
    [Subjects.EventFilter(EntityType.Customer)]));
```

| Einstellung | Bedeutung |
|---|---|
| `Integration__Enabled` | Verbindung zu NATS (Outbox senden, Consumer) |
| `Integration__Capture` | lokale Änderungen in die Outbox schreiben |
| `Integration__Apply` | Änderungen anderer Systeme übernehmen |
| `Integration__System` | Name des Moduls auf dem Bus (`crm`, `inv`) |
| `Integration__Url`, `__Username`, `__Password`, `__CredsFile` | Verbindung |
| `Integration__Replicas` | Repliken für Streams/KV (lokal 1, Cluster 3) |

## Erstabgleich

1. Beide Systeme laufen mit `Capture=true`, `Apply=false`: Jede Änderung landet im Stream `EVENTS`, übernommen wird
   noch nichts.
2. Jedes System veröffentlicht seinen Bestand als Snapshot (OrderTrack/CRM: Startoption `--integration-snapshot`, als
   Job mit demselben Image). Ein Snapshot legt die Verknüpfung (globale ID = lokale ID) und die Feldstempel an, schickt den
   vollständigen Stand nach `snap.v1.…` und füllt den Gesamtstand im KV-Bucket `uns`. Werte ohne bekannte Änderungszeit
   tragen den Zeitstempel 1970 (Unix-Epoche), damit jede echte Änderung sie schlägt.
3. Probelauf `swms-sync match` (ändert nichts): Er liest die Snapshots beider Systeme und ordnet sie zu.
   - Kunden: gleiche ID = verknüpft; USt-IdNr. = sicher; Name + PLZ oder Name + Ort = wahrscheinlich; Name allein bzw.
     Firmen-E-Mail-Domain + Ort = möglich.
   - Ansprechpartner innerhalb zugeordneter Kunden: E-Mail = sicher, Vor- und Nachname = wahrscheinlich.
   - Produkte: Artikelnummer = sicher, Name = wahrscheinlich.
   - Mehrdeutige Treffer werden nie automatisch zugeordnet.

   Der Bericht `match-report.html` zeigt die Zuordnungen, Feldunterschiede mit vorgeschlagenem Wert (jüngere Änderung,
   sonst der nicht-leere Wert, sonst das bevorzugte System) und was nur in einem System existiert. `match-report.json`
   ist die Eingabe für das Anwenden.
4. Anwenden (folgt): Verknüpfungen auf beiden Seiten angleichen, danach `Apply=true`.

```
SWMS_NATS_URL=nats://localhost:4222 SWMS_NATS_USER=admin SWMS_NATS_PASSWORD=… \
  dotnet run --project tools/Swms.Integration.Cli -- match --a crm --b inv --out ./abgleich
dotnet run --project tools/Swms.Integration.Cli -- status     # Streams, Consumer, KV
```

Der Bericht enthält Kontaktdaten von Kunden: nicht einchecken, nicht weitergeben.

## Tests

```bash
dotnet test                                   # Unit-Tests
nats-server -js &                             # optional: Integrationstests
SWMS_NATS_URL=nats://localhost:4222 dotnet test
```
