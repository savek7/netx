# Oddzielne klucze techniczne i identyfikatory publiczne

Encje wymagające własnego klucza mają domyślnie techniczny klucz `long` generowany przez PostgreSQL. Encja udostępniana klientom HTTP lub innym modułom może dodatkowo mieć stały `PublicId` typu `Guid`, którego unikalność obowiązuje w obrębie tabeli. Dwa identyfikatory pozwalają niezależnie dobierać klucze do relacji bazodanowych i utrzymywać stabilne odwołania w kontraktach publicznych. Przy pierwszym zapisie aplikacja generuje UUIDv4, jeśli `PublicId` jest pusty. Zaufany import może podać dotychczasowy identyfikator.

Moduł `Default` stosuje te same nazwy w encji `Example` i w tabeli `Examples`. Migracja początkowa tworzy generowany klucz `Id` typu `bigint` i unikalną kolumnę `PublicId` typu `uuid`. Odpowiedź HTTP nadal zwraca GUID w polu `id`.

Przejście z wcześniejszego schematu odbywa się przez ręczne odtworzenie bazy modułu `Default` wraz z historią migracji. Migracja początkowa tworzy schemat w pustej bazie, a dane z wcześniejszej bazy wymagają osobnego przeniesienia.
