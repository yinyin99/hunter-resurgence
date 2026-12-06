// The posts the feed had compiled in before the news lived in the database (schema 36): inserted when the table has no row (every start checks), with every translation they had. The second, which offered the backup tool, is gone from the seed (a database that already holds it keeps it until the operator hides it: `admin news hide 2`); the other two keep their ids.
// Their links are brand keys (`link:<key>`, docs/server.md#news): the website and the launcher turn them into the project's own links.
namespace Resurgence.Server;

static class NewsSeed
{
    /// <summary>One language of a seeded post: title, body (Markdown) and the text of its link.</summary>
    public sealed record Text(string Lang, string Title, string Body, string LinkText);

    /// <summary><paramref name="Slot"/> is the asset slot of the post's picture, the one the feed showed it with before the posts were rows.</summary>
    public sealed record Post(int Id, long Published, string Link, string Slot, Text[] Texts);

    static long At(int y, int mo, int d, int h) => new DateTimeOffset(y, mo, d, h, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    public static readonly Post[] Posts =
    [
        new(1, At(2026, 11, 9, 11), "link:source", "competition-hero-170026",
        [
            new("en", "Hunter Resurgence is in development",
                "The community server is being built in the open. Accounts, restoring your backup and this website are taking shape, and the server opens to the public soon.",
                "Follow the project on GitHub"),
            new("cs", "Hunter Resurgence je ve vývoji",
                "Komunitní server vzniká veřejně. Účty, obnova zálohy i tento web postupně nabírají podobu a server se brzy otevře veřejnosti.",
                "Sledujte projekt na GitHubu"),
            new("da", "Hunter Resurgence er under udvikling",
                "Fællesskabsserveren bygges åbent. Konti, gendannelse af din backup og dette websted tager form, og serveren åbner snart for alle.",
                "Følg projektet på GitHub"),
            new("de", "Hunter Resurgence ist in Entwicklung",
                "Der Community-Server entsteht in aller Öffentlichkeit. Konten, die Wiederherstellung Ihres Backups und diese Website nehmen Gestalt an; der Server öffnet bald für alle.",
                "Das Projekt auf GitHub verfolgen"),
            new("es", "Hunter Resurgence está en desarrollo",
                "El servidor comunitario se está construyendo a la vista de todos. Las cuentas, la restauración de tu copia de seguridad y esta web van tomando forma, y el servidor abrirá al público pronto.",
                "Sigue el proyecto en GitHub"),
            new("fi", "Hunter Resurgence on kehitteillä",
                "Yhteisöpalvelinta rakennetaan avoimesti. Tilit, varmuuskopion palautus ja tämä sivusto ovat muotoutumassa, ja palvelin avautuu pian kaikille.",
                "Seuraa projektia GitHubissa"),
            new("fr", "Hunter Resurgence est en développement",
                "Le serveur communautaire se construit en toute transparence. Les comptes, la restauration de votre sauvegarde et ce site prennent forme, et le serveur ouvrira bientôt au public.",
                "Suivre le projet sur GitHub"),
            new("hu", "A Hunter Resurgence fejlesztés alatt áll",
                "A közösségi szerver nyilvánosan épül. A fiókok, a mentésed visszaállítása és ez a weboldal készülőben van, a szerver hamarosan megnyílik a nyilvánosság előtt.",
                "Kövesd a projektet a GitHubon"),
            new("it", "Hunter Resurgence è in sviluppo",
                "Il server della community viene costruito in modo aperto. Gli account, il ripristino del tuo backup e questo sito stanno prendendo forma, e il server aprirà presto al pubblico.",
                "Segui il progetto su GitHub"),
            new("nb", "Hunter Resurgence er under utvikling",
                "Fellesskapsserveren bygges åpent. Kontoer, gjenoppretting av sikkerhetskopien din og denne nettsiden tar form, og serveren åpner for alle snart.",
                "Følg prosjektet på GitHub"),
            new("nl", "Hunter Resurgence is in ontwikkeling",
                "De communityserver wordt openlijk gebouwd. Accounts, het terugzetten van je back-up en deze website krijgen vorm, en de server opent binnenkort voor het publiek.",
                "Volg het project op GitHub"),
            new("pl", "Hunter Resurgence jest w trakcie tworzenia",
                "Serwer społeczności powstaje otwarcie. Konta, przywracanie kopii zapasowej i ta strona nabierają kształtu, a serwer wkrótce zostanie otwarty dla wszystkich.",
                "Śledź projekt na GitHubie"),
            new("pt-BR", "O Hunter Resurgence está em desenvolvimento",
                "O servidor comunitário está sendo construído de forma aberta. Contas, a restauração do seu backup e este site estão tomando forma, e o servidor abre ao público em breve.",
                "Acompanhe o projeto no GitHub"),
            new("pt-PT", "Hunter Resurgence está em desenvolvimento",
                "O servidor da comunidade está a ser construído de forma aberta. As contas, a restauração da sua cópia de segurança e este site estão a ganhar forma, e o servidor abre ao público em breve.",
                "Acompanha o projeto no GitHub"),
            new("ro", "Hunter Resurgence este în dezvoltare",
                "Serverul comunității este construit în mod deschis. Conturile, restaurarea backup-ului dvs. și acest site prind contur, iar serverul se deschide în curând publicului.",
                "Urmăriți proiectul pe GitHub"),
            new("ru", "Hunter Resurgence в разработке",
                "Сервер сообщества создаётся открыто. Аккаунты, восстановление вашей резервной копии и этот сайт обретают форму, а сервер скоро откроется для всех.",
                "Следите за проектом на GitHub"),
            new("sl", "Hunter Resurgence je v razvoju",
                "Strežnik skupnosti nastaja odprto. Računi, obnovitev vaše varnostne kopije in to spletno mesto dobivajo obliko, strežnik pa se bo kmalu odprl za javnost.",
                "Spremljajte projekt na GitHubu"),
            new("sv", "Hunter Resurgence är under utveckling",
                "Communityservern byggs öppet. Konton, återställning av din säkerhetskopia och den här webbplatsen tar form, och servern öppnar för allmänheten snart.",
                "Följ projektet på GitHub"),
            new("tr", "Hunter Resurgence geliştirme aşamasında",
                "Topluluk sunucusu herkesin gözü önünde geliştiriliyor. Hesaplar, yedeğinizi geri yükleme ve bu web sitesi şekilleniyor; sunucu yakında herkese açılacak.",
                "Projeyi GitHub'da takip edin"),
        ]),
        new(3, At(2026, 11, 17, 20), "link:source", "competition-hero-170039",
        [
            new("en", "Launcher 0.31: Game check and \"Report a problem\" feature added",
                "The launcher now checks your game before every hunt: version, files, folder, Steam and setup. If something is wrong, it tells you how to fix it. If the game is not found, choose its folder in Settings, Game Folder. If the game won't start, Settings, Report a problem sends us your logs.",
                "Follow the project on GitHub"),
            new("cs", "Launcher 0.31: kontrola hry a funkce „Nahlásit problém“",
                "Launcher nyní před každým lovem zkontroluje vaši hru: verzi, soubory, složku, Steam a nastavení. Pokud něco nefunguje, poradí vám, jak to opravit. Pokud hru nenajde, vyberte její složku v Nastavení, Složka hry. Pokud se hra nespustí, Nastavení, Nahlásit problém nám pošle vaše protokoly.",
                "Sledujte projekt na GitHubu"),
            new("da", "Launcher 0.31: Spiltjek og funktionen „Rapportér et problem“ tilføjet",
                "Launcheren tjekker nu dit spil før hver jagt: version, filer, mappe, Steam og opsætning. Hvis noget er galt, fortæller den, hvordan du løser det. Hvis spillet ikke findes, skal du vælge dets mappe under Indstillinger, Spilmappe. Hvis spillet ikke starter, sender Indstillinger, Rapportér et problem os dine logfiler.",
                "Følg projektet på GitHub"),
            new("de", "Launcher 0.31: Spielprüfung und Funktion „Ein Problem melden“ hinzugefügt",
                "Der Launcher prüft jetzt vor jeder Jagd Ihr Spiel: Version, Dateien, Ordner, Steam und Einrichtung. Stimmt etwas nicht, sagt er Ihnen, wie Sie es beheben. Wird das Spiel nicht gefunden, wählen Sie seinen Ordner unter Einstellungen, Spieleverzeichnis. Wenn das Spiel nicht startet, sendet Einstellungen, Ein Problem melden uns Ihre Protokolle.",
                "Das Projekt auf GitHub verfolgen"),
            new("es", "Launcher 0.31: comprobación del juego y función «Informar de un problema»",
                "El launcher ahora comprueba tu juego antes de cada caza: versión, archivos, carpeta, Steam y configuración. Si algo falla, te dice cómo solucionarlo. Si no encuentra el juego, elige su carpeta en Configuración, Carpeta del juego. Si el juego no se inicia, Configuración, Informar de un problema nos envía tus registros.",
                "Sigue el proyecto en GitHub"),
            new("fi", "Launcher 0.31: pelin tarkistus ja „Ilmoita ongelmasta“ -toiminto lisätty",
                "Launcher tarkistaa nyt pelisi ennen jokaista metsästystä: version, tiedostot, kansion, Steamin ja asetukset. Jos jokin on pielessä, se kertoo, miten sen korjaa. Jos peliä ei löydy, valitse sen kansio kohdasta Asetukset, Pelin kansio. Jos peli ei käynnisty, Asetukset, Ilmoita ongelmasta lähettää meille lokitiedostosi.",
                "Seuraa projektia GitHubissa"),
            new("fr", "Launcher 0.31 : vérification du jeu et fonction « Signaler un problème » ajoutées",
                "Le launcher vérifie désormais votre jeu avant chaque chasse : version, fichiers, dossier, Steam et configuration. Si quelque chose ne va pas, il vous explique comment le corriger. Si le jeu est introuvable, choisissez son dossier dans Paramètres, Répertoire du jeu. Si le jeu ne démarre pas, Paramètres, Signaler un problème nous envoie vos journaux.",
                "Suivre le projet sur GitHub"),
            new("hu", "Launcher 0.31: játékellenőrzés és „Probléma bejelentése” funkció hozzáadva",
                "A launcher mostantól minden vadászat előtt ellenőrzi a játékodat: a verziót, a fájlokat, a mappát, a Steamet és a beállítást. Ha valami nincs rendben, megmondja, hogyan javíthatod. Ha a játék nem található, válaszd ki a mappáját a Beállítások, Játékmappa menüben. Ha a játék nem indul el, a Beállítások, Probléma bejelentése elküldi nekünk a naplóidat.",
                "Kövesd a projektet a GitHubon"),
            new("it", "Launcher 0.31: aggiunti il controllo del gioco e la funzione «Segnala un problema»",
                "Il launcher ora controlla il tuo gioco prima di ogni caccia: versione, file, cartella, Steam e configurazione. Se qualcosa non va, ti dice come risolvere. Se il gioco non viene trovato, scegli la sua cartella in Impostazioni, Cartella di gioco. Se il gioco non si avvia, Impostazioni, Segnala un problema ci invia i tuoi log.",
                "Segui il progetto su GitHub"),
            new("nb", "Launcher 0.31: Spillsjekk og funksjonen «Rapporter et problem» lagt til",
                "Launcheren sjekker nå spillet ditt før hver jakt: versjon, filer, mappe, Steam og oppsett. Hvis noe er galt, forteller den hvordan du fikser det. Hvis spillet ikke blir funnet, velg mappen under Innstillinger, Spillmappe. Hvis spillet ikke starter, sender Innstillinger, Rapporter et problem oss loggene dine.",
                "Følg prosjektet på GitHub"),
            new("nl", "Launcher 0.31: spelcontrole en functie „Een probleem melden” toegevoegd",
                "De launcher controleert nu je spel vóór elke jacht: versie, bestanden, map, Steam en installatie. Als er iets mis is, vertelt hij hoe je het oplost. Wordt het spel niet gevonden, kies dan de map ervan bij Instellingen, Spelmap. Als het spel niet start, stuurt Instellingen, Een probleem melden ons je logbestanden.",
                "Volg het project op GitHub"),
            new("pl", "Launcher 0.31: dodano sprawdzanie gry i funkcję „Zgłoś problem”",
                "Launcher sprawdza teraz Twoją grę przed każdym polowaniem: wersję, pliki, folder, Steam i konfigurację. Jeśli coś jest nie tak, podpowie, jak to naprawić. Jeśli gry nie znaleziono, wybierz jej folder w Ustawieniach, Folder gry. Jeśli gra się nie uruchamia, Ustawienia, Zgłoś problem wysyła nam Twoje logi.",
                "Śledź projekt na GitHubie"),
            new("pt-BR", "Launcher 0.31: verificação do jogo e recurso \"Relatar um problema\" adicionados",
                "O launcher agora verifica o seu jogo antes de cada caçada: versão, arquivos, pasta, Steam e configuração. Se algo estiver errado, ele diz como corrigir. Se o jogo não for encontrado, escolha a pasta dele em Ajustes, Pasta do Jogo. Se o jogo não iniciar, Ajustes, Relatar um problema envia seus logs para nós.",
                "Acompanhe o projeto no GitHub"),
            new("pt-PT", "Launcher 0.31: verificação do jogo e funcionalidade «Comunicar um problema» adicionadas",
                "O launcher agora verifica o seu jogo antes de cada caçada: versão, ficheiros, pasta, Steam e configuração. Se algo estiver errado, diz-lhe como corrigir. Se o jogo não for encontrado, escolha a pasta dele em Definições, Pasta do jogo. Se o jogo não iniciar, Definições, Comunicar um problema envia-nos os seus registos.",
                "Acompanha o projeto no GitHub"),
            new("ro", "Launcher 0.31: verificarea jocului și funcția „Raportează o problemă” adăugate",
                "Launcherul vă verifică acum jocul înainte de fiecare vânătoare: versiunea, fișierele, folderul, Steam și configurarea. Dacă ceva nu este în regulă, vă spune cum să remediați. Dacă jocul nu este găsit, alegeți folderul lui în Setări, Folderul jocului. Dacă jocul nu pornește, Setări, Raportează o problemă ne trimite jurnalele dvs.",
                "Urmăriți proiectul pe GitHub"),
            new("ru", "Лаунчер 0.31: добавлены проверка игры и функция «Сообщить о проблеме»",
                "Лаунчер теперь проверяет вашу игру перед каждой охотой: версию, файлы, папку, Steam и настройку. Если что-то не так, он подскажет, как это исправить. Если игра не найдена, выберите её папку в Настройках, Папка с игрой. Если игра не запускается, Настройки, Сообщить о проблеме отправит нам ваши журналы.",
                "Следите за проектом на GitHub"),
            new("sl", "Launcher 0.31: dodana preverjanje igre in funkcija »Prijavi težavo«",
                "Launcher zdaj pred vsakim lovom preveri vašo igro: različico, datoteke, mapo, Steam in nastavitev. Če je kaj narobe, vam pove, kako to popraviti. Če igre ne najde, izberite njeno mapo v Nastavitvah, Mapa igre. Če se igra ne zažene, Nastavitve, Prijavi težavo nam pošlje vaše dnevnike.",
                "Spremljajte projekt na GitHubu"),
            new("sv", "Launcher 0.31: Spelkontroll och funktionen ”Rapportera ett problem” tillagda",
                "Launchern kontrollerar nu ditt spel före varje jakt: version, filer, mapp, Steam och inställning. Om något är fel berättar den hur du åtgärdar det. Om spelet inte hittas, välj dess mapp under Inställningar, Spelmapp. Om spelet inte startar skickar Inställningar, Rapportera ett problem dina loggar till oss.",
                "Följ projektet på GitHub"),
            new("tr", "Launcher 0.31: Oyun denetimi ve “Sorun bildir” özelliği eklendi",
                "Launcher artık her avdan önce oyununuzu denetliyor: sürüm, dosyalar, klasör, Steam ve kurulum. Bir sorun varsa nasıl düzeltileceğini söyler. Oyun bulunamazsa Ayarlar, Oyun Klasörü bölümünden klasörünü seçin. Oyun başlamazsa Ayarlar, Sorun bildir bize günlüklerinizi gönderir.",
                "Projeyi GitHub'da takip edin"),
        ]),
    ];

    /// <summary>The posts and their texts, shown from the day they were written, each with the asset slot of the picture it had, and not pinned.</summary>
    public static void Insert(Db con)
    {
        foreach (var p in Posts)
        {
            con.Exec("INSERT INTO news (id, published, until, link, picture, pinned, hidden, updated) VALUES (?, ?, NULL, ?, ?, 0, 0, ?)", p.Id, p.Published, p.Link, News.SlotPrefix + p.Slot, p.Published);
            foreach (var t in p.Texts)
                con.Exec("INSERT INTO news_texts (news_id, lang, title, body, link_text) VALUES (?, ?, ?, ?, ?)", p.Id, t.Lang, t.Title, t.Body, t.LinkText);
        }
    }
}
