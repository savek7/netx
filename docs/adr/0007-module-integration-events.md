---
status: accepted
---

# Publiczne i trwałe zdarzenia integracyjne modułów

Moduły mogą reagować na zatwierdzone fakty biznesowe innych modułów. Kontrakt zdarzenia należy do wydawcy i stanowi część jego `PublicApi`. Zdarzenia uzupełniają metody publicznego API opisane w [ADR 0001](0001-module-mediator-boundary.md). Metody obsługują operacje, których wyniku potrzebuje wywołujący.

Zapis faktu biznesowego i odpowiadającego mu komunikatu do skrzynki nadawczej (transactional outbox) odbywa się w tej samej transakcji. Po jej zatwierdzeniu dostarczanie można wznowić po restarcie hosta. Komunikat zachowuje identyfikator przy ponowieniu dostarczenia. Każdy odbiorca obsługuje powtórzenie bez ponownego wykonania skutku biznesowego.

Handlery zdarzeń domenowych działają w procesie i w granicach modułu. Kończą pracę przed zatwierdzeniem zapisu, aby ich zmiany zostały zatwierdzone razem ze zmianą, która wywołała zdarzenie. Błąd handlera zatrzymuje zapis. Reakcje innych modułów zaczynają się po zatwierdzeniu transakcji wydawcy.

Agregaty, które zgłaszają zdarzenia, mogą użyć wspólnej klasy bazowej z kolekcją oczekujących zdarzeń domenowych. `SaveChangesAsync` zbiera zdarzenia ze śledzonych obiektów i uruchamia ich handlery kolejno przed zapisem. Wybrany handler jawnie tworzy zdarzenie integracyjne i dodaje je do Outbox. Przy oczekujących zdarzeniach synchroniczne `SaveChanges` zgłasza błąd wskazujący `SaveChangesAsync`.

Moduły jawnie rejestrują handlery domenowe i subskrypcje integracyjne w `IModule.RegisterServices`. Dispatcher rozwiązuje je przez DI. Host podczas startu sprawdza unikalność identyfikatorów aktywnych subskrypcji.

Pierwszy transport korzysta z PostgreSQL i zadania `BackgroundService` działającego w hoście aplikacji. Odbiorca zapisujący w PostgreSQL rejestruje w skrzynce odbiorczej (transactional inbox) identyfikatory subskrypcji i zdarzenia w tej samej transakcji co swoją zmianę biznesową. Unikalność tej pary pozwala każdemu odbiorcy wykonać własną reakcję i rozpoznać jej ponowienie.

Outbox i stan dostaw należą do schematu wydawcy, a Inbox do schematu odbiorcy. Kontrakt komunikatu w Outbox to JSON ze stałą nazwą zdarzenia i wersją. Identyfikator zdarzenia odróżnia jego wystąpienie od innych zdarzeń dotyczących tego samego rekordu. Dane zdarzenia wskazują rekord udostępniany przez moduł za pomocą jego identyfikatora publicznego.

Każda subskrypcja ma trwały identyfikator i niezależny stan dostawy. Workery mogą działać w kilku replikach hosta i uzgadniają przejmowanie dostaw w PostgreSQL. Dostawy mogą następować w dowolnej kolejności.

Worker zakłada rezerwację z terminem wygaśnięcia w krótkiej transakcji, korzystając z `FOR UPDATE SKIP LOCKED`. Handler działa po zwolnieniu blokady. Wygasłą rezerwację może przejąć inny worker, a stan dostawy aktualizuje tylko właściciel aktualnej rezerwacji.

Wydawca zapisuje nowe dostawy dla subskrypcji aktywnych w chwili zapisu. Wyłączenie odbiorcy wstrzymuje jego zapisane dostawy do ponownego włączenia. Po włączeniu odbiorca podejmuje wcześniejsze zaległości oraz nowe dostawy.

Po błędzie worker planuje ponowienie z rosnącym opóźnieniem. Po wyczerpaniu limitu zachowuje nieudaną dostawę i informację o ostatnim błędzie. Ręczne wznowienie zachowuje oryginalny identyfikator zdarzenia.

Operator wznawia pojedynczą nieudaną dostawę udokumentowanym poleceniem SQL, wskazując identyfikator zdarzenia i subskrypcji. Polecenie obejmuje wyłącznie dostawy w stanie błędu.

Outbox domyślnie przechowuje potwierdzone dostawy przez 30 dni od potwierdzenia. Konfiguracja przyjmuje liczbę dni, w tym 365, wartość 0 oznaczającą usunięcie przy najbliższym sprzątaniu po potwierdzeniu oraz opcję bezterminową. Oczekujące oraz nieudane dostawy pozostają dostępne do wznowienia. Treść zdarzenia można usunąć po potwierdzeniu wszystkich jego dostaw i upływie ich retencji. Inbox bezterminowo zachowuje minimalną parę identyfikatorów potrzebną do rozpoznania ponowienia.

## Weryfikacja

Pierwszy scenariusz tworzy `Example` w module `Default`. Testowy moduł odbiorcy buduje z jego zdarzenia prostą projekcję do odczytu. Testy z PostgreSQL sprawdzają, czy:

- Błąd handlera domenowego pozostawia bazę bez nowego `Example` i bez wpisu Outbox.
- Worker wznawia dostawę po restarcie i może przejąć wygasłą rezerwację.
- Awaria po zapisie odbiorcy i przed potwierdzeniem Outbox pozostawia jeden skutek biznesowy mimo ponowienia dostawy.
- Dwie repliki mogą przetwarzać niezależne dostawy, a błąd jednej subskrypcji pozwala dostarczyć zdarzenie pozostałym.
- Sprzątanie respektuje retencję i zachowuje dane potrzebne do wznowienia oraz deduplikacji.
