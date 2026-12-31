# Sürüm Geçmişi / Changelog

## [Yayımlanmadı]

## [1.6.1]

### Eklenenler
- **Her siteye farklı iz:** Siteler sizi çizim ve ses ölçümüyle tanıyamasın diye eklenen sapma artık her sitede başkadır. Önceden aynı oturumda bütün siteler aynı izi görüyordu ve bir izleyici sizi bununla siteden siteye tanıyabilirdi.
- **Ekran boyutu ve yazı tipleri gizli:** Siteler gerçek ekran boyutunuz yerine en yaygın ölçüyü görür; Office'le ya da sizin sonradan yüklediğiniz yazı tiplerini bulması da zorlaşır. Sitenin kendi yazı tipleri ve tam ekran eskisi gibi çalışır.
- **Ara sayfalar atlanır:** Facebook, Instagram, YouTube, Reddit, LinkedIn, Bing ve benzerlerinin yalnızca tıklamanızı kaydeden sayfaları atlanır, doğrudan gideceğiniz siteye gidilir. Tehlikeli bağlantı uyarısı gösteren sayfalar ve alışveriş ortaklık bağlantıları atlanmaz.
- **Daha çok izleme eki silinir:** Posta ve reklam ağlarının bağlantılara eklediği dokuz kod daha temizlenir.

### Düzeltilenler
- **Çelişen cihaz bilgisi:** Sayfanın arka planda çalışan kodu, korumanın gizlediği gerçek işlemci bilgisini görebiliyordu. Artık sayfanın gördüğünün aynısını görür.

## [1.6.0]

### Eklenenler
- **Yenilenen Ayarlar:** Kısa adlı, renkli simgeli bir menü; aynı işe yarayan ayarlar bir arada. Yazılar bilgisayar bilmeyen birinin de anlayacağı sözlerle yeniden yazıldı ("Önbellek" yerine "Geçici dosyalar" gibi) ve her ayar açılınca ne olacağını söyler. Menüler, kalkan, şifreler, indirmeler ve uyarı pencereleri de aynı dille yazıldı: "Konteyner" artık "Ayrı hesap", "Bölünmüş ekran" artık "İki sekmeyi yan yana göster". Sekmelerle ilgili her şey "Sekmeler"de, renk ve düzen "Görünüm"de durur. Temaların ilk iki sırası görünür, gerisi istenince açılır.
- **Ayarlar'da ana sayfa:** Ana sayfadaki "Özelleştir" panelinde ne varsa artık Ayarlar > Ana sayfa'da da var: düzenler, arka plan, kutular, saat, kısayollar ve boyut. En üstteki canlı önizleme her seçimi hemen gösterir.
- **Ana sayfayı yerinde özelleştirme:** "Özelleştir" artık sayfanın yanında bir panel açar ve her seçim o anda görünür. Tek dokunuşluk üç düzen (Sade, Günlük, Odak), hazır manzaralar, her gün başka bir manzara, adınızla karşılama ve boyut seçimi. Vurgu rengi fotoğraftan alınabilir; kutuların görünümü, kısayolların biçimi, saat ve renk de oradan seçilir. Beğendiğiniz hâli "Benim düzenim" olarak saklayabilirsiniz. Yeni gelen seçeneklerin yanında bir süre "Yeni" yazar.
- **Ana sayfa kutuları:** Yapılacaklar, Notlarım, Takvim, Hava durumu, Geri sayım, Odak süresi, Son kapatılanlar ve Okuma listesi. Hepsi baştan kapalıdır ve bilgisayarınızda kalır; gizli pencerede kişisel olanlar görünmez. Hava durumu için yazdığınız şehir Open-Meteo'ya gider ve yalnızca siz basınca yenilenir.
- **Sürükleyip sıralama:** Ana sayfadaki kutular ve kısayollar tutup sürükleyerek sıralanır. Kısayola sağ tıklayıp adını değiştirebilir, sık gezdiğiniz siteyi sabitleyebilirsiniz.
- **Şifrelerde site simgeleri:** Simgeler şifre listesinde, giriş kutusundaki öneride ve anahtar panelinde görünür. Eksikler yalnızca siz basınca sitenin kendisinden istenir ve şifrelerinizle birlikte kilitli saklanır.

### Düzeltilenler
- **Vetra nerelere bağlanır:** Hakkında sayfasındaki metin "hiçbir yere bağlanmaz" diye başlıyor, sonra kendiliğinden bağlandığı yerleri sayıyordu. Artık kendiliğinden ve siz isteyince bağlandığı yerler ayrı ayrı yazar.
- **Başka siteden gömülen videolar:** Sayfanın içindeki oynatıcının istekleri, oynatıcının değil dıştaki sayfanın adıyla gidiyordu; bunu denetleyen video sunucuları isteği reddediyor, oynatıcı "232011" hatası veriyordu. Artık isteği yapan sayfanın adı gider. Sayfanın tam adresi yine başka sitelere gönderilmez.

## [1.5.5]

### Eklenenler
- **Mutlak sessizlik modu ilk açılışta sorulur:** Vetra'yı ilk kez açan kişi, Vetra'nın kendiliğinden güncellenip güncellenmeyeceğini kendisi seçer. Yanıt verilene kadar Vetra kendiliğinden internete bağlanmaz. Vetra'yı zaten kullananların ayarı değişmez.
- **Bütün güncellemeler kalkanda:** Vetra, reklam ve güvenlik listeleri, uzantılar ve korumalı video parçası tek bölümde. Her birinin en son ne zaman güncellendiği yazar, "Şimdi güncelle" hepsini birden denetler. Mutlak sessizlik modu da oradan açılıp kapanır.
- **Vetra'nın şifrelerini kapatma:** Bitwarden gibi başka bir şifre uygulaması kullananlar için tek anahtar (Ayarlar > Şifreler ve doldurma, ilk açılış tanıtımı ya da Şifreler > Seçenekler). Kapalıyken Vetra kaydetmeyi ve doldurmayı önermez, giriş kutularına karışmaz, anahtar düğmesi gizlenir. Kayıtlı şifreler silinmez.

### Düzeltilenler
- **Giriş kutusunda çalışmayan tuşlar:** Vetra'nın hesap listesi açık olmasa bile giriş kutusunda ok tuşları ve Esc, okun ardından basılan Enter siteye ulaşmıyordu; başka bir şifre uygulamasının listesinde gezilemiyordu.

## [1.5.4]

### Eklenenler
- **Şifreleri başka tarayıcıdan taşıma:** İlk açılış tanıtımında ve Şifreler > Seçenekler'de, Brave, Chrome, Edge ve Firefox için nereye basılacağını adım adım gösteren bir rehber. Dosyayı kişi kendi tarayıcısından kaydeder; Vetra şifreleri alır, sonra dosyayı silmeyi önerir.

### Düzeltilenler
- **Yanlış seçilen dosya:** İçinde şifre olmayan bir dosya seçilince Vetra "0 şifre eklendi" deyip o dosyayı silmeyi öneriyordu. Artık dosyaya dokunmaz ve doğru dosyayı seçmenizi ister.
- **Çoğalan kayıtlar:** Aynı dosya ikinci kez alınınca adresi olmayan kayıtlar yeniden eklenmiyor.

## [1.5.3]

### Eklenenler
- **İlk açılış tanıtımı:** Dört kısa adımda şifrelerin nasıl durduğu, Windows PIN'i ile ana parolanın farkı ve yedek parolanın neden gerektiği anlatılır. Ayarlar > Vetra hakkında'dan yeniden açılabilir.
- **Yedek parola adımı:** Şifreler PIN'le kurulunca yedek olarak bir ana parola istenir; eklenmezse Şifreler sayfasında hatırlatılır. Windows PIN'i kurulu değilse kurulumdan önce söylenir.
- **Çipe bağlı PIN'e geçiş:** Windows PIN'i sonradan kurulduysa Şifreler sayfası daha güvenli açılışa geçmeyi önerir. Yeni yolun açtığı denendikten sonra eski kayıt silinir.
- **Şifre önerisi sırası:** En son kullandığınız hesap en üstte durur ve "Son kullanılan" yazar. Sayfada bir e-posta ya da kullanıcı adı yazdıysanız, şifre alanında önce o hesap önerilir; adı ve şifreyi ayrı sayfalarda soran sitelerde de.

### Düzeltilenler
- **Yarım kalan güncelleme:** Güncelleme kurulurken Vetra açılırsa eski ve yeni dosyalar karışabiliyordu. Yeni sürüm artık yanda hazırlanıp eskisiyle bir anda değiştirilir; Vetra açıksa hiçbir dosyaya dokunulmaz.
- **İki profilde Windows PIN'i:** İkinci profilde PIN'le açmayı etkinleştirmek birinci profilinkini bozuyordu.
- **Kaybolan şifre listesi:** E-postayı yazıp şifre alanına geçince liste açılır açılmaz kapanıyordu.
- **Kapanmayan paneller:** Adres önerileri, menüler, kalkan ve diğer paneller sayfaya tıklayınca kapanır.
- **Gizli arama kısayolları kaldırıldı:** "yt music" yazınca sormadan YouTube'da "music" aranıyordu; "w", "so", "gh" ve "maps" ile başlayanlarda ve arama motorunun önerilerinde de aynısı oluyordu. Yazdığınız artık olduğu gibi aranır.

## [1.5.2]

### Eklenenler
- **Yeni Şifreler ekranı:** Solda hesaplarınız, sağda seçtiğiniz hesap. Her bilginin adı üstünde, "Kopyala", "Göster", "Siteyi aç" gibi işlemler yazıyla yanında. Zayıf ya da tekrar kullanılan şifrede ne yapmanız gerektiği yazar.
- **Sade dil:** Ayarlar, şifreler ve indirmelerdeki kısaltmalar ve teknik sözler (TPM, DoH, WebRTC, SHA-256, "kasa"…) düz Türkçeye çevrildi. İndirmelerdeki yazısız simgelerin yerini yazılı düğmeler aldı; düğme ve kartlar daha yuvarlak.
- **Uzantılar kendiliğinden güncellenir:** Günde bir kez bakılır, imzası denetlenir ve Vetra'nın bir sonraki açılışında kullanılır. Daha fazla izin isteyen sürüm size sorulmadan kurulmaz. Sessizlik modunda bakılmaz; Ayarlar > Uzantılar'dan kapatılabilir.
- **Bilgisayardan dosya açma:** Ctrl+O, Araçlar menüsündeki "Dosya aç" ya da adres çubuğuna yazılan dosya yolu.

### Düzeltilenler
- **Konum:** Siteler konumu alamıyordu. Artık Windows'un konum hizmeti kullanılır; çevredeki kablosuz ağlar Google'a gönderilmez.
- **Silinen yer imi ve şifrelerin geri gelmesi:** Klasör eşitlemede silinen kayıt bir sonraki eşitlemede geri geliyordu; artık öbür bilgisayardan da silinir.
- **Yazılan dosya yolu** öneri için arama motoruna gönderilmez.
- **Sekmeye dönünce sayfanın baştan diziliyor olması:** Gizlenen sekme sıfır boyuta küçültülüyor, dönünce yeniden açılıyordu. Sayfa artık boyutunu ve kaydırma yerini korur, hemen görünür. Arka plandaki sekmeler Chrome'daki gibi daha az çalışır; ses sürer.
- **Gizli pencerede hızlı önizleme (Alt+tık) ve kenar panelleri:** Normal profille açılıyor, sitelere normal penceredeki çerezler gidiyordu. Artık gizli oturumla açılır. Reklam, izleyici ve oltalama koruması bu pencerelerde de çalışır.
- **Sitelerin açtığı pencereler:** Ödeme, banka, fatura ve giriş sayfalarının açtığı pencere artık açan sayfaya bağlı gerçek bir sekmedir; "açılır pencere engellendi" uyarıları ve boş kalan pencereler düzelir. Yeni sekmeye gönderilen formun verisi kaybolmaz.
- **Gönderilen formun kaybolması:** Adresinde izleme parametresi olan bir form gönderilince yazılanlar siliniyordu.
- **Kaybolan yazılar ve kapanmayan sekmeler:** Kaydedilmemiş yazısı olan sekme ya da pencere kapatılırken sorulur. Böyle sekmeler kapandıktan sonra arka planda çalışmayı sürdürüyordu.
- **Ayarların, yer imlerinin ya da geçmişin silinmesi:** Açılışta dosya bir an okunamazsa boş sayılıp üzerine yazılıyordu. Artık beklenir; yine okunamazsa dosyanın kopyası (`.kurtarma`) saklanır.
- **Uzantılar:** Mağazadan inen paketin imzası denetlenir. Yeni Chromium isteyen uzantılar da yüklenebilir.
- **İndirme klasörü:** Windows'ta başka sürücüye taşınmış İndirilenler klasörü tanınır.
- **İngilizce arayüz:** "Güvenli bağlantı kurulamadı" sayfası çevrildi.

## [1.5.1]

### Eklenenler
- **Korumalı içerik (DRM):** Ayarlar > Genel'den açılırsa Google'ın Widevine parçası doğrudan Google'dan indirilir, imzası denetlenir ve korumalı video ile müzik oynar. Varsayılan kapalıdır, kapatınca silinir. Yayını yalnızca Google'ın onayladığı tarayıcılara veren siteler (ör. Netflix) yine çalışmayabilir.
- **Korumalı yayın uyarısı:** Netflix, Disney+ ve Prime Video gibi sitelere girince yayının Vetra'da açılmayabileceği söylenir; sayfa tek tıkla Edge'de açılabilir.

### Düzeltilenler
- **Güncellemenin inip kurulmaması:** İndirme artık yüzdesiyle gösterilir ve sekme değişince kaybolmaz. Bitince ayrı bir kurulum penceresi açılmaz: "Yeniden başlat ve kur" demek ya da Vetra'yı kapatmak yeter. Takılan indirme bırakılır ve nedeni yazılır; paket açılırken Vetra donmaz.
- **Açık temalarda kaybolan logo:** Sekmedeki, "Hakkında"daki ve kurulum penceresindeki logo artık zeminin rengine uyar. Nord gibi temalarda gri kolu da seçilir.
- **Açık temada gizli pencere:** Sekme şeridi açık mor oldu, yazılar okunur.
- **Okunmayan düğme yazıları ve anahtarlar:** Vurgu renginin üstündeki yazı, koyu ile beyazdan daha okunaklı olanıdır (Gruvbox, Synthwave, Gece Moru, Karbon, Gül, Kızıl ve Latte'de değişti). Açık anahtarın topuzu Grafit temasında artık görünür.
- **Yeni sekmede kaybolan yazılar:** Arka plan olarak düz renk seçilince logo, yazılar ve arama kutusu temaya değil o renge uyar; koyu temada beyaz, açık temada siyah arka plan okunur.
- **Klavyeyle gezinme:** Ayarlardaki anahtarlarda ve menüde klavye odağı bir çerçeveyle gösterilir.
- **Yeni sekmedeki gizlilik cümlesi** Vetra'nın kurduğu bağlantıları (filtre listeleri, güncelleme) artık doğru anlatır.

## [1.5.0]

### Eklenenler
- **Tek tasarım dili (Fluent 2):** Şifreler ve İndirmeler sayfaları ile panelleri yeniden düzenlendi. Köşeler, yazı boyutları, metin alanları ve seçiciler bütün ekranlarda aynı ölçüyü kullanır.
- **Şifre doldurma listesi:** Giriş alanının altında kısa bir hesap listesi açılır; yazdıkça süzülür, ok tuşları ve Enter ile seçilir, Esc ile kapanır.

### Düzeltilenler
- **Değişen şifrenin güncellenmemesi:** Şifre değiştirme formlarında eski şifre yeni sanılabiliyordu. Vetra artık yeni şifreyi alır, hangi hesabın değiştiğini eski şifreden ya da iki adımlı girişte yazılan addan bulur, emin olamazsa sorar. Kasa kilitliyken de güncelleme önerilir.
- **Sekmeye dönünce sayfanın baştan yüklenmesi:** Sekmeler beş dakikada uyutuluyordu. Süre iki saat oldu (eski ayarı 5 dakika ya da daha az olanlarda da); yazısı gönderilmemiş ya da videosu yarım kalmış sekme uyutulmaz, uyanan sekme kaldığı yere döner.
- **Çökünce eski sekmelerin açılması:** Açık sekmeler yalnızca düzgün kapanışta kaydediliyordu. Artık birkaç saniyede bir kaydedilir.
- **Sekme kapatırken çökme olasılığı:** Sekme kapanırken motor, penceresi yok edilmeden önce kapatılır ve geliştirici araçları bağlantısı motorun kendi iş parçacığında bir kez bırakılır.
- **Orta tık ve Ctrl+tık:** Bağlantı yeni sekme yerine bulunulan sekmede açılıyordu.
- **Windows'un eski bir Vetra'yı açması:** Varsayılan tarayıcı kaydı başka bir kopyayı gösteriyorsa kurulu Vetra bunu açılışta düzeltir.

## [1.4.1]

1.3.0 ve 1.4.0 ayrıca yayımlanmadı; onların yenilikleri de bu sürümle gelir: MP4 (H.264/AAC) video ve ses, otomatik güncelleme, başka tarayıcıdan aktarma, uzantıların yeniden başlatmadan yönetimi, yeniden çalışan donanım hızlandırma ve çok sayıda düzeltme. Ayrıntılar `CHANGELOG.md` dosyasındadır.

### Eklenenler
- **Oturum izi:** Çerezler şifreli saklanıyorsa, Google hesabı kapanınca saati ve nedeni (Google mı sildi, süresi mi doldu) bilgisayardaki `cookies.log` dosyasına yazılır. Çerezlerin değeri yazılmaz, hiçbir yere gönderilmez.
- **İptal edilen sertifikalar:** Çalındığı ya da yanlış verildiği için iptal edilmiş sertifikaların listesi (Chrome'un kullandığı liste) günde bir alınır, imzası denetlenir ve bir sonraki açılışta uygulanır. Böyle bir siteye "yine de devam et" denemez. "Listeleri kendiliğinden güncelle" ayarıyla kapatılır.

### Düzeltilenler
- **Vetra yeniden açıldıktan sonra Google'dan çıkılması:** Chromium, Google oturumunu bu bilgisayara bağlayıp anahtarını arka planda yeniler. Vetra kapanırken çerezleri silince bu bağ kopuyor, anahtar bir daha yenilenmiyordu. Bağlı oturumun çerezleri artık profilde kalır, diğer sitelerinki eskisi gibi silinir. Güncellemeden sonra Google'a bir kez yeniden girmek gerekir.
- **Oturum anahtarının kaybolması:** Bir site oturum anahtarını yenilerken başka bir siteye geçilirse Vetra yeni anahtarı üçüncü taraf sanıp atıyordu. Google gibi anahtarı sık yenileyen siteler bu yüzden hesaptan çıkarabilir.
- **Aynı adlı iki çerez:** Bir sitenin giriş çereziyle aynı adı taşıyan bölümlenmiş (Partitioned) bir çerez varsa, Vetra yeniden açılınca giriş çerezinin yerine o geçiyordu.
- **Gömülü yabancı sitelerde koruma:** Parmak izi koruması, GPC ve listelerin site kuralları, sayfaya gömülü başka sitelerin çerçevelerinde (reklamlar ve izleyiciler çoğunlukla buradadır) çalışmıyordu.
- **Şifreli DNS ve vekil sunucu Vetra'nın kendi isteklerine de uygulanır:** Liste ve güncelleme denetimi gibi istekler bu ayarları atlayıp Windows'un DNS'ini kullanıyordu.
- **Motorun açılıştaki Google istekleri:** Chromium her açılışta Google'a saati ve aramadaki yapay zekâ kipinin uygunluğunu soruyordu; ikisi de kapatıldı.

## [1.4.0]

1.3.0 ayrıca yayımlanmadı; aşağıdaki 1.3.0 yenilikleri de bu sürümle gelir.

### Eklenenler
- **Listelerin site kuralları:** Reklam listelerindeki siteye özel kurallar (`+js`, `$redirect`, `$popup`, `$important`, `$generichide`) uygulanır; "reklam engelleyicini kapat" uyarılarının çoğunu bunlar önler. Listeden yalnızca veri okunur, çalışan kod Vetra'nındır.
- **İndirmeler:** Sadeleşen panel, dosyaların Windows'taki kendi simgesi, "Yeniden indir", satır içinde SHA-256 doğrulama; bir site birden fazla dosya indirmek isteyince sorulur.
- **MP4 (H.264/AAC) video ve ses:** Yalnızca bu biçimi kullanan sitelerdeki videolar artık oynar. Çözme işini Windows yapar, Vetra H.264/AAC çözücüsü içermez; "Donanım ivmesini kapat" açıkken MP4 video oynamaz. Motor (CEF 158) kaynak kodundan derlendi; defter ve yamalar `tools/ColabCef` klasöründedir.

### Düzeltilenler
- **Google'dan çıkış yapılması:** Son çerezler bazı kapanışlarda (Windows'un kapanması gibi) kaydedilmiyordu; artık her kapanışta kaydedilir.
- **"Google ile oturum aç" kutusu çıkan sitelerde Vetra tümden çöküyordu.** Bu kutu kapatıldı; siteler her zamanki giriş penceresini açar.
- **Sayfa yüklenirken kapatınca çökme.**
- **Önbelleği silince çökme:** Ayarlar'dan silince ya da "çıkarken önbelleği sil" açıkken Vetra çöküyor, son çerezler de kaydedilmiyordu (1.0.0'dan beri).
- **İzin soruları:** Yanıtsız kalan soru siteyi kalıcı olarak engellemez ve sonraki soruları bekletmez; Vetra'da değiştirilen izin motorda da geçerli olur. Gizli pencerede verilen izinler diske yazılmaz.
- **Bölünmüş ekran:** Başka bir sekmeye geçip dönünce yarılardan biri uyutulmuş kalıyor, tıklanmıyor ve yazılmıyordu; artık ikisi de uyanır. Tıklanan yarı etkin olur, adres çubuğu ona geçer. Bir yarı kapatılınca kalan sayfa pencereyi doldurur; sekmeye sağ tıklayınca "Etkin sekmeyle yan yana böl" görünür.
- **Kamera ve mikrofon ayrı sorulur:** Yalnızca kameraya izin verilen bir site mikrofonu da sorulmadan açabiliyordu.
- **Geri alınan izin** açık sayfada da hemen geçerli olur; gizli pencerede değiştirilen izin diske yazılmaz.
- **Ekran paylaşımı (Meet, Discord):** Sorulmadan reddediliyordu; artık her seferinde sorulur. Şimdilik yalnızca ekranın tamamı, sessiz paylaşılabilir; tek pencere seçilemez.
- **Yanıtsız kalan izinler:** Panoyu okuma, ev ağındaki cihazlara ve bu bilgisayardaki programlara (e-imza gibi) bağlanma istekleri sonsuza kadar bekliyordu; artık sorulur.
- **Bilgi çubuğundan sonra klavye:** "İzin ver" gibi bir düğmeye basınca sayfaya yeniden tıklamadan yazılamıyordu.
- **Kalkan bir sitede kapatılınca gerçekten kapanır:** Alt alan adlarında da; daha önce bazı korumalar açık kalıyordu.
- **SHA-256'ya basınca pencerenin kilitlenmesi;** aynı adlı dosyaların birbirinin üstüne yazılması; konum sorulurken dosyanın iki kez inmesi.
- **Uzantı pencereleri, yan paneller ve hızlı önizlemeden inen dosyalar** da listede görünür, aynı adlı dosyanın üstüne yazmaz ve riskli dosya uyarısından geçer.
- **Uzantı simgeleri araç çubuğundan kaldırıldı:** Uzantının penceresi Uzantılar düğmesindeki listeden açılır (önceden hiç açılmıyordu).
- **Motor günlüğü tutulmaz:** Windows'un tanılama izlemesi açıkken ziyaret edilen adresler `cef_debug.log` dosyasına yazılabiliyordu.
- **Donanım hızlandırma kapalı kalıyordu:** 1.2.0'dan beri Chromium'un ekran kartı işlemi açılışta çöküyor, sayfalar ve videolar yalnızca işlemciyle çiziliyordu; WebGL hiç çalışmıyordu. Video çözme, WebGL ve sayfa çizimi yeniden ekran kartını kullanır.

### Bilinen sınırlar
- Widevine DRM (Netflix, Spotify vb.) yoktur.

## [1.3.0]

### Eklenenler
- **Otomatik güncelleme:** Yeni sürüm arka planda indirilir, imzası ve SHA-256 özeti doğrulanır; siz onaylayınca ya da Vetra kapanırken kurulur. Ayarlar > Vetra hakkında'dan "Yalnızca bildir" ya da "Kapalı" seçilebilir. Mutlak Sessizlik Modu'nda ve gizli pencerede hiçbir şey denetlenmez; taşınabilir kopya yalnızca haber verir.
- **Uzantılar yeniden başlatmadan:** Uzantı ekleme, açma/kapatma ve kaldırma hemen uygulanır; açık sayfayı yenilemek yeterlidir. Bunun için ağ portu açılmaz.
- **Uzantı simgeleri:** Açık uzantıların simgeleri araç çubuğunda görünür; tıklayınca uzantının kendi penceresi açılır.
- **Başka tarayıcıdan aktarma:** Chrome, Edge, Brave, Vivaldi, Opera, Opera GX ve Firefox profillerinden yer imleri ve isteğe bağlı olarak geçmiş alınır. Şifrelere ve çerezlere dokunulmaz.
- **SHA-256 doğrulama:** İnen dosyanın özeti İndirilenler'den hesaplanıp beklenen değerle karşılaştırılabilir.
- **Site verileri:** Çerez penceresinde sitenin localStorage kayıtları da görülür ve silinir; pencere kalkan panelinden de açılır.
- **Sayfayı tek dosya kaydetme:** Sayfa, resimleriyle birlikte tek dosya (MHTML) olarak kaydedilebilir.
- **Ekran görüntüsü düğmesi:** Görünen alan ya da tam sayfa seçilebilir.

### Düzeltilenler
- **Yavaş açılış:** Pencere artık sayfanın yüklenmesini beklemeden görünür; yavaş açılan bir site pencereyi geciktirmez.
- **Güncelleme indirirken bellek:** Paket belleğe alınmadan doğrudan diske yazılır.
- **Parola anahtarları (passkey):** 1.1.0 notundaki "Windows Hello yoktur" bilgisi yanlıştı. Windows Hello'nun bilgisayarda kurulu olması gerekir (Windows Ayarlar > Hesaplar > Oturum açma seçenekleri).

### Bilinen sınırlar
- MP4 (H.264/AAC) video-ses (1.4.0'da eklendi) ve Widevine DRM (Netflix, Spotify vb.) bu sürümde yoktur.

## [1.2.0]

### Eklenenler
- **Özel tema oluşturucu:** Ayarlar > Görünüm'de arka plan, araç çubuğu ve yazı rengini seçerek kendi temanızı yapın; diğer tonlar bu üç renkten otomatik üretilir. Dışa/içe aktarma ile paylaşılabilir.
- **Arayüz ölçeği:** Vetra'nın kendi arayüzünü (menüler, sekmeler, ayarlar) %90 ile %150 arasında büyütün ya da küçültün. Web sayfaları etkilenmez.
- **Sekme genişliği:** Yatay sekme şeridinde bir sekmenin en fazla genişliği (Dar / Normal / Geniş).
- **Saat tasarımları:** Ana sayfadaki saat için 6 tasarım: İnce, Kalın, Daktilo, Parlak, Saat ve tarih, Analog (Ayarlar > Görünüm > Ana sayfada neler görünsün).
- **Ana sayfa saati ayarları:** Saat için ayrı bir bölüm: tasarım galerisi, 12/24 saat, saniye ve tarih seçenekleri.
- **Yeni sekme simgesi:** Yeni sekme ve ana sayfa sekmesinde artık Vetra simgesi görünür.

### Düzeltilenler
- **Açılış/kapanış titremesi:** Pencere önce boş bir üst şerit olarak, sonra parça parça beliriyordu; artık ilk sayfa hazır olunca tek seferde açılır, kapanırken de hemen gizlenir.
- **Çerez uyuşmazlığı (Google girişi):** Vetra düzgün kapanmazsa (çökme, işlemin sonlandırılması) profilde kalan eski çerez ile kasadan geri yüklenen çerez aynı çerezin iki biçimini oluşturabiliyordu; site iki değer görüp girişi reddediyordu. Geri yüklemeden önce çakışan eski biçim silinir.
- **Kurulum penceresi:** Tek tık kurulum dosyası çalıştırılınca Vetra Kurulum penceresi arkada açılabiliyordu; artık öne gelir.

### Değişenler
- **Varsayılanlar:** Sağ kenar çubuğu ve çalışma alanı düğmesi yeni kurulumlarda kapalı gelir (var olan ayarlarınız korunur; Ayarlar'dan açılır).
- **Görev yöneticisi:** Chromium'un yardımcı işlemleri (sayfa, GPU, ağ) artık Chrome ve Brave gibi `Vetra.exe`'nin kendisi; "CefSharp.BrowserSubprocess" adıyla görünmüyor.

## [1.1.0]

### Düzeltilenler
- **Tuş kısayolları:** Sayfa odaktayken F5, Ctrl+R, Ctrl +/-/0, Ctrl+T, Ctrl+W vb. çalışmıyordu; Chromium tuşları yutuyordu. Klavye işleyicisi eklendi. AltGr ile `#`, `$`, `{` yazarken çalışmalar kısayol sanılmıyor.
- **Dosya yükleme:** Dosya seç / yükle pencereleri Windows'un kendi penceresiyle, Vetra'ya bağlı açılıyor (klasör seçme ve "farklı kaydet" dahil).
- **İzinler:** Kamera, mikrofon, konum ve bildirim istekleri "sor" durumunda sessizce reddediliyordu; artık bilgi çubuğunda soruluyor ve karar o site için kaydediliyor.
- **Giriş pencereleri:** HTTP kimlik doğrulama (router, NAS, ara sunucu) ve geçersiz sertifika uyarısı (varsayılan "hayır") geri geldi.
- **Harici bağlantılar:** "Her zaman izin ver" denen mailto:, steam: gibi bağlantılar açılmıyordu.
- **Gizli pencere:** Aynı gizli pencerenin sekmeleri artık oturumu paylaşıyor; tek kullanımlık sekme kapanınca bellek içi oturumu hemen bırakılıyor.
- **Google / Microsoft girişi:** Giriş sırasında kendi alan adları arasında (accounts.google.com ↔ youtube.com ↔ google.com.tr, login.live.com ↔ microsoftonline.com) taşınan çerezler "üçüncü taraf" sayılıp kesiliyordu. Bu iki sağlayıcının kendi arasındaki istekler artık engellenmiyor; başka sitelerin onlara attığı istekler yine engelleniyor.
- **Yazım denetimi:** Metin kutularında yanlış yazılan sözcüklerin altı çizilir ve sağ tıkta öneriler çıkar. Windows'un kendi sözlükleri kullanılır, hiçbir şey indirilmez.
- **Bilinen sınırlar (CEF):** MP4 (H.264/AAC) video-ses, Widevine DRM (Netflix vb.) ve Windows Hello parola anahtarları bu motor sürümünde yoktur.
- **Sekme simgeleri:** Sekmelerde site simgesi (favicon) görünmüyordu; Sessizlik Modu, kullanıcının açtığı sayfanın kendi simgesinin indirilmesini de engelliyordu.
- **Sayfa çökmesi:** Çöken sayfa sonsuz yenileme döngüsüne girmiyor.
- **Diğer:** `file://` ile yerel dosya açma, iptal/bozulan indirmelerin bellekten temizlenmesi.

### Eklenenler
- **JavaScript pencereleri:** `alert`, `confirm`, `prompt` ve "sayfadan ayrılınsın mı" pencereleri Vetra temalı ve hangi sitenin konuştuğunu gösteriyor.
- **Arka planda aç:** Orta tık / Ctrl+tık ile açılan bağlantılar aktif sekmeyi değiştirmiyor.
- **Bağlantı önizlemesi:** Fare bir bağlantının üstüne gelince hedef adres sol altta görünüyor.
- **"X ile giriş" pencereleri:** Bilinen kimlik sağlayıcıların (Google, Microsoft, GitHub, Apple, Facebook, Discord, Twitch, X) kullanıcı tıklamasıyla açılan pencereleri `window.opener` bağını koruyor.
- **Dil ve kimlik:** Sitelere arayüz dilinize uygun `Accept-Language` gidiyor; kullanıcı aracısı (User-Agent) sade Chrome dizesi. Chromium'un kendi parola ve otomatik doldurması kapalı.
- **Donanım ivmesini kapat:** Ayarlar > Performans; siyah ekran/titreme yaşayanlar için (yeniden başlatınca geçerli).
- **Dosya bırakma koruması:** Sayfaya yanlışlıkla bırakılan dosya sayfayı `file:///` adresine döndürüp form verisini kaybettirmiyor; dosya yeni sekmede açılıyor.

## [1.0.1]

### Eklenenler
- **Tek tık kurulum dosyası (`Vetra-Kurulum-1.0.1.exe`):** Çift tıklayınca paket geçici klasöre açılır ve Vetra'nın kendi kurulum penceresi başlar; ağa bağlanmaz. Taşınabilir `Vetra-1.0.1-win-x64.zip` paketi de sürümle birlikte yayınlanır. Sürüm iş akışı ikisini de üretir.

### Düzeltmeler
- **Uygulama içi güncelleme sınırı:** İndirme üst sınırı 250 MB idi, çok dosyalı CEF paketi (~274 MB) bunu aştığı için güncellemeler reddedilirdi. Sınır 700 MB yapıldı.

## [1.0.0] — Bağımsız Chromium / CEF

> **Büyük Mimari Geçiş:** Vetra, `1.0.0` sürümüyle birlikte Microsoft Edge WebView2 bağımlılığını tamamen geride bırakarak kendi bağımsız **Chromium Embedded Framework (CEF 158 / Chromium 158)** motoruna geçti. Eski `0.7.2` sürümündeki tüm özellikler %100 korundu; üzerine motor düzeyinde gizlilik, ağ kontrolü ve performans yetenekleri eklendi.

### Öne Çıkan Büyük Değişiklikler (0.7.2 → 1.0.0)

- **Sıfır Microsoft / Edge WebView2 Bağımlılığı:**
  - `Microsoft.Web.WebView2` projeden ve kurulum gereksinimlerinden tamamen kaldırıldı (`CefSharp.Wpf.HwndHost 158.0.70`, `Chromium 158`).
  - Motor düzeyinde gereksiz arka plan ağ bağlantıları, bileşen güncelleyici, alan adı güvenilirliği, eşitleme ve ping telemetrisi (`disable-background-networking`, `disable-component-update`, `disable-domain-reliability`, `disable-sync`, `no-pings`) başlatma bayraklarıyla kapatıldı.
- **Yerleşik DNS-over-HTTPS (DoH):**
  - *Ayarlar > Ağ ve bağlantı* altına **DNS-over-HTTPS** yönetimi eklendi: **Cloudflare (önerilen)**, **Quad9**, **Özel DoH adresi** (`https://...` doğrulamalı) veya **Kapalı**.
  - Chromium'un global `Local State` dosyasına (`dns_over_https`) doğrudan uygulanır.
- **Ağ Katmanında Gerçek 3. Taraf Çerez Engelleme:**
  - `VetraCefCookieAccessFilter` (`CanSendCookie` / `CanSaveCookie`) ve `profile.cookie_controls_mode` tercihi eklendi.
  - Sıkı izleme koruması açıkken tüm dış HTTP/HTTPS alt kaynak ve alt çerçeve isteklerinde 3. taraf çerez gönderimi ve kaydı C++/CEF ağ katmanında engellenir; 1. taraf alt alanlara ve site istisnalarına saygı gösterilir.
- **Tüm Kaynaklı Depolama ve HTTP Önbellek Temizliği:**
  - `VetraProfile.ClearBrowsingDataAsync` artık çerezler silinmeden önce aktif sayfa, mevcut çerez alan adları ve son gezinme geçmişinden kaynakları toplar; çerezler, HTTP disk önbelleği (`ClearHttpCache` + CDP) ve tüm kaynaklardaki DOM depolaması (`Storage.clearDataForOrigin`, `storageTypes = "all"`) eksiksiz temizlenir.
- **Chrome Uzantıları Deneyimi ve Tek Tıkla Yeniden Başlatma:**
  - `--load-extension` ile Chrome/Edge uzantı desteği ve `manifest.json` `"key"`/klasör yolu üzerinden gerçek Chromium 32 karakterlik uzantı kimliği (`ComputeExtensionId`) eklendi.
  - Mağaza çubuğu, araç çubuğu uzantı paneli ve *Ayarlar > Uzantılar* sayfasında uzantı ekleme, açma/kapama ve kaldırma sonrasında tek tıkla **"Şimdi yeniden başlat"** (`App.Restart` + `--restart-wait`) sunulur.
- **Çok Dosyalı CEF Kurulumcu ve İmzalı Güncelleyici:**
  - Kurulumcu (`Installer.cs`), tüm CEF çalışma zamanını (`libcef.dll`, `icudtl.dat`, `locales/`, alt süreçler) `%LOCALAPPDATA%\Programs\Vetra` klasörüne temiz biçimde kopyalar.
  - Uygulama içi imzalı güncelleyici (`Updater.cs` & `MainWindow.Update.cs`), ECDSA P-256 + SHA-256 doğrulamasının ardından çok dosyalı `Vetra-*.zip` sürümlerini indirip geçici klasöre açar ve `--install` ile günceller.
  - Önceki sürümlerdeki `%LOCALAPPDATA%\Vetra` kullanıcı verileri (ayarlar, şifre kasası, yer imleri, geçmiş, çerez kasası) ve varsa `VetraCef` / `Tarayici` verileri otomatik korunur ve taşınır.
- **WebView2 → CEF Motor Eşliği (0.7.2 Özelliklerinin Tamamı Korundu):**
  - Reklam, izleyici, kozmetik ve oltalama koruma motorları, HTTPS yükseltme, izleme parametresi temizliği, Mutlak Sessizlik Modu ve ağ günlüğü, WebRTC yerel IP sızıntısı engelleme, sıkı Referer ve parmak izi gürültüsü.
  - HTML5 medya sesi algılama (`IsDocumentPlayingAudio`), kullanıcı/klavye/fare yakınlaştırma senkronizasyonu (`ZoomFactorChanged`), sayfa içi çeviri, sekme önizleme yakalama, PDF yazdırma ve DevTools.
  - AES-256-GCM / Argon2id / DPAPI şifre kasası, TOTP (RFC 6238), şifreli çerez kasası (`cookies.vetra`), şifreli klasör eşitleme ve tuzak dosyalar (honeypot).
  - Konteyner ve tek kullanımlık sekmeler, uyuyan sekmeler, dikey sekmeler, bölünmüş ekran, çalışma alanları, sağ kenar panelleri ve hızlı notlar, Force Dark, QR kod, kullanıcı betikleri, çok bağlantılı hızlı indirme, 30 hazır tema / 8 düzen stili / 8 çevrimdışı duvar kağıdı ve tam Türkçe/İngilizce arayüz (`719/719`).

---

### English Summary (1.0.0)

- **Independent Chromium (CEF 158) Engine:** Replaced Microsoft Edge WebView2 with `CefSharp.Wpf.HwndHost 158.0.70` (`0` WebView2 dependencies). Background networking, component updates, domain reliability, sync, and pings are disabled via CEF startup flags.
- **Built-in DNS-over-HTTPS (DoH):** Cloudflare, Quad9, custom DoH URL, or Off configured in *Settings > Network & connections* and applied to Chromium `Local State`.
- **Network-Level 3rd-Party Cookie Blocking:** `VetraCefCookieAccessFilter` (`CanSendCookie` / `CanSaveCookie`) + `profile.cookie_controls_mode` enforces strict 3rd-party cookie blocking on subresources/subframes while respecting 1st-party subdomains and per-site exceptions.
- **Complete Data & Cache Clearing:** `ClearBrowsingDataAsync` clears cookies, HTTP disk cache (`ClearHttpCache` + CDP), and `Storage.clearDataForOrigin` (`storageTypes = "all"`) across current/cookie/history origins.
- **Extensions UX:** Added real Chromium `--load-extension` ID computation (`ComputeExtensionId`) and 1-click **"Restart now"** (`App.Restart`) across the store prompt, toolbar popup, and Settings.
- **Multi-File CEF Installer & Signed Zip Updater:** `Installer.cs` copies the full CEF runtime to `%LOCALAPPDATA%\Programs\Vetra` while preserving all `%LOCALAPPDATA%\Vetra` user data; `Updater.cs` supports ECDSA-P256 + SHA-256 verified `.zip` releases alongside `.exe`.
- **100% Feature Parity with 0.7.2:** All privacy, vault, tab, customization, download, and TR/EN localization (`719/719`) features carried over intact.

## [0.7.2] — 2026-12-16

- WebView2 tabanlı son alfa sürüm: WebRTC IP sızıntısı önleme, sıkı Referer, parmak izi koruması, yan paneller, çalışma alanları, kullanıcı betikleri, Force Dark, QR kod, çok bağlantılı indirmeler, 30 tema ve gömülü duvar kağıtları.
