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
snap.v1.<enterprise>.<domain>.<entity>.<id>          Snapshots         Stream SNAPSHOT (Erstabgleich)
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

## Tests

```bash
dotnet test                                   # Unit-Tests
nats-server -js &                             # optional: Integrationstests
SWMS_NATS_URL=nats://localhost:4222 dotnet test
```
