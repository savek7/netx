# Oddzielne klucze techniczne i identyfikatory publiczne

Encje wymagające własnego klucza mają domyślnie techniczny klucz `long` generowany przez PostgreSQL. Encja udostępniana klientom HTTP lub innym modułom może dodatkowo mieć stały `PublicId` typu `Guid`, którego unikalność obowiązuje w obrębie tabeli. Dwa identyfikatory pozwalają niezależnie dobierać klucze do relacji bazodanowych i utrzymywać stabilne odwołania w kontraktach publicznych. Przy pierwszym zapisie aplikacja generuje UUIDv4, jeśli `PublicId` jest pusty. Zaufany import może podać dotychczasowy identyfikator.

Moduł `Default` dodaje w kolejnej migracji generowany klucz główny `TechnicalId` typu `bigint`. PostgreSQL nadaje go również istniejącym rekordom. Model encji mapuje `Id` na `TechnicalId`, a `PublicId` na dotychczasową kolumnę `Id` typu `uuid`, której unikalność wymusza baza. Odpowiedź HTTP nadal zwraca GUID w polu `id`.

Poprzedni host może po migracji czytać i zapisywać rekordy za pomocą dotychczasowej kolumny `Id`. Migracja działa przed wymianą hosta zgodnie z [ADR 0002](0002-postgresql-migrations.md).
