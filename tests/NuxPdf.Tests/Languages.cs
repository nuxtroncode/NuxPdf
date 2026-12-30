/// <summary>
/// A sentence of ordinary business text in each language that the README names as one the built-in fonts work with (NUXPDF-289).
/// They were written for these tests, and no native reader has checked them.
/// </summary>
internal static class Languages
{
    /// <param name="Code">The language as <c>Document.Language</c> takes it.</param>
    /// <param name="Name">Its name in English, as the README has it.</param>
    /// <param name="OwnName">Its name in itself.</param>
    /// <param name="Sentence">With the language's quotation marks and an amount of money.</param>
    /// <param name="Letters">The letters it has beside those of English, small and capital; for another alphabet the whole of it.</param>
    public sealed record Language(string Code, string Name, string OwnName, string Sentence, string Letters)
    {
        public override string ToString() => Code;
    }

    private const string Russian = "абвгдеёжзийклмнопрстуфхцчшщъыьэюяАБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯ";

    public static readonly Language[] All =
    [
        new("af", "Afrikaans", "Afrikaans", "“Dankie vir u bestelling!” Die faktuur van R1 250,00 vir ses stoele en ’n tafel moet vóór Donderdag betaal word; môre sê ons vir u wanneer die voertuig kom, en die reëls bly dieselfde.", "áéèêëíîïóôöúûüýÁÉÈÊËÍÎÏÓÔÖÚÛÜÝ"),
        new("sq", "Albanian", "Shqip", "„Faleminderit për porosinë!“ Fatura prej 1.250,00 lekësh për gjashtë karrige dhe një tavolinë paguhet deri të enjten; çmimi përfshin dërgesën.", "çëÇË"),
        new("az", "Azerbaijani", "Azərbaycan dili", "“Sifarişiniz üçün təşəkkür edirik!” Altı stul və işıqlı ağac masa üçün 1.250,00 ₼ məbləğində hesabı İyun ayının sonuna qədər ödəyin.", "çəğıöşüÇƏĞİÖŞÜ"),
        new("eu", "Basque", "Euskara", "«Eskerrik asko zure eskaeragatik!» Sei aulki eta mahai baten faktura, 1.250,00 €, osteguna baino lehen ordaindu behar da; Iruñean entregatuko dugu.", "çñüÇÑÜ"),
        new("be", "Belarusian", "Беларуская", "«Дзякуем за ваш заказ!» Рахунак на 1250,00 руб. за шэсць крэслаў і новы стол трэба аплаціць да чацвярга; аб’ём пастаўкі ёсць у дадатку.", "абвгдеёжзійклмнопрстуўфхцчшыьэюяАБВГДЕЁЖЗІЙКЛМНОПРСТУЎФХЦЧШЫЬЭЮЯ"),
        new("bs", "Bosnian", "Bosanski", "„Hvala na narudžbi!” Račun od 1.250,00 KM za šest stolica i smeđi ormarić platite do četvrtka.", "čćđšžČĆĐŠŽ"),
        new("bg", "Bulgarian", "Български", "„Благодарим за поръчката!“ Фактурата от 1250,00 € за шест стола, щори и ъглов шкаф се плаща до четвъртък; ще я получите още утре.", "абвгдежзийклмнопрстуфхцчшщъьюяѝАБВГДЕЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЬЮЯЍ"),
        new("ca", "Catalan", "Català", "«Gràcies per la seva comanda!» La factura de 1.250,00 € per la instal·lació de la plaça és aquí: això no té cap càrrec més, i Núria la pagarà dilluns.", "àçèéíïòóúü·ÀÇÈÉÍÏÒÓÚÜ"),
        new("hr", "Croatian", "Hrvatski", "„Hvala na narudžbi!” Račun od 1.250,00 € za šest stolica, ležaj i smeđi ormarić platite do četvrtka.", "čćđšžČĆĐŠŽ"),
        new("cs", "Czech", "Čeština", "„Děkujeme za objednávku!“ Faktura na 1 250,00 Kč za židle, stůl a šest křesel je splatná v září; číslo účtu najdete níže.", "áčďéěíňóřšťúůýžÁČĎÉĚÍŇÓŘŠŤÚŮÝŽ"),
        new("da", "Danish", "Dansk", "»Tak for din ordre!« Regningen på 1.250,00 kr. for æbler, øl og brød skal betales før påske.", "æøåéÆØÅÉ"),
        new("nl", "Dutch", "Nederlands", "‘Bedankt voor uw bestelling!’ De factuur van € 1.250,00 voor één geïsoleerde deur en twee ijskasten moet vóór 31 maart worden betaald.", "áéëíïóöúüĳÁÉËÍÏÓÖÚÜĲ"),
        new("en", "English", "English", "“Thank you for your order!” Please pay £1,250.00 for the café’s new façade by 31 March.", "æçéèêëïôœÆÇÉÈÊËÏÔŒ"),
        new("et", "Estonian", "Eesti", "„Täname tellimuse eest!“ Arve summas 1250,00 € kuue tooli ja öökapi eest tuleb tasuda märtsi lõpuks; tšekk jõuab teieni õhtul.", "äõöüšžÄÕÖÜŠŽ"),
        new("fil", "Filipino", "Filipino", "“Salamat sa inyong order!” Ang singil na ₱1,250.00 para sa anim na upuan at isang mesa ay dapat bayaran bago mag-Huwebes; nasa kay G. Peña ang resibo.", "ñáàâéèêíìîóòôúùûÑÁÀÂÉÈÊÍÌÎÓÒÔÚÙÛ"),
        new("fi", "Finnish", "Suomi", "”Kiitos tilauksestanne!” Lasku, 1 250,00 €, on maksettava pääsiäiseen mennessä; šekki ei käy, ja työ alkaa keväällä.", "äöåšžÄÖÅŠŽ"),
        new("fr", "French", "Français", "«\u00A0Merci pour votre commande\u00A0!\u00A0» Le château a reçu la facture nº\u00A042\u00A0: 1\u00A0250,00\u00A0€ à régler dès août. Où est l’œuvre\u00A0?", "àâæçéèêëîïôœùûüÿÀÂÆÇÉÈÊËÎÏÔŒÙÛÜŸ"),
        new("gl", "Galician", "Galego", "«Grazas polo seu pedido!» A factura de 1.250,00 € por seis cadeiras e unha mesa págase antes do xoves; mañá sairá o camión, e así non haberá atraso.", "áéíïñóúüÁÉÍÏÑÓÚÜ"),
        new("de", "German", "Deutsch", "„Vielen Dank für Ihre Bestellung!“ Die Rechnung über 1.250,00 € für Öl, Äpfel und Übergrößen ist am 31. März fällig.", "äöüßÄÖÜẞ"),
        new("el", "Greek", "Ελληνικά", "«Ευχαριστούμε για την παραγγελία σας!» Το τιμολόγιο των 1.250,00 € για έξι καρέκλες και ένα τραπέζι πληρώνεται έως τις 31 Μαΐου.", "αβγδεζηθικλμνξοπρσςτυφχψωάέήίόύώϊϋΐΰΑΒΓΔΕΖΗΘΙΚΛΜΝΞΟΠΡΣΤΥΦΧΨΩΆΈΉΊΌΎΏΪΫ"),
        new("ha", "Hausa", "Hausa", "“Mun gode da odarku!” A biya kuɗin kujeru shida da teburi ɗaya, ₦1,250.00, kafin ranar Alhamis; ƙofar ɓangarenmu a buɗe take.", "ɓɗƙƴƁƊƘƳ"),
        new("hu", "Hungarian", "Magyar", "„Köszönjük a rendelését!” A hűtőről és az új bútorról szóló, 1 250 Ft összegű számla húsvétig fizetendő.", "áéíóöőúüűÁÉÍÓÖŐÚÜŰ"),
        new("is", "Icelandic", "Íslenska", "„Takk fyrir pöntunina!“ Reikningurinn, 1.250 kr., er fyrir þrjú borð, sæng og ýmis áhöld; það á að greiða hann í maí.", "áðéíóúýþæöÁÐÉÍÓÚÝÞÆÖ"),
        new("id", "Indonesian", "Bahasa Indonesia", "“Terima kasih atas pesanan Anda!” Faktur sebesar Rp1.250.000 untuk enam kursi dan satu meja harus dibayar paling lambat hari Kamis.", "éÉ"),
        new("ga", "Irish", "Gaeilge", "“Go raibh maith agat as d’ordú!” Tá an sonrasc ar €1,250.00 le híoc roimh an gCáisc; úsáid an uimhir thagartha, más féidir é.", "áéíóúÁÉÍÓÚ"),
        new("it", "Italian", "Italiano", "«Grazie per l’ordine!» La fattura è di 1.250,00 €: si può pagare già lunedì, perché la merce arriverà più tardi.", "àèéìíòóùúÀÈÉÌÍÒÓÙÚ"),
        new("kk", "Kazakh", "Қазақ тілі", "«Тапсырысыңыз үшін рақмет!» Алты орындық және бір үстел үшін 1250,00 ₸ шотты бейсенбіге дейін төлеңіз; ғимаратқа дейін жеткізу тегін.", Russian + "әғқңөұүһіӘҒҚҢӨҰҮҺІ"),
        new("lv", "Latvian", "Latviešu", "„Paldies par pasūtījumu!” Rēķins par 1250,00 € par sešiem krēsliem un četriem ķīļiem jāapmaksā līdz jūnijam; ģipsis un žogs jau ir ceļā pie viņa.", "āčēģīķļņšūžĀČĒĢĪĶĻŅŠŪŽ"),
        new("lt", "Lithuanian", "Lietuvių", "„Ačiū už jūsų užsakymą!“ Sąskaitą už šešias kėdes, stalą ir įrankius, 1250,00 €, prašome apmokėti iki gegužės 31 d.; pristatęs prekes, vairuotojas paskambins.", "ąčęėįšųūžĄČĘĖĮŠŲŪŽ"),
        new("mk", "Macedonian", "Македонски", "„Ви благодариме за нарачката!“ Сметката од 1.250,00 ден. за шест столчиња, ѕвонче, ќебе и меѓуградски превоз се плаќа до четврток.", "абвгдѓежзѕијклљмнњопрстќуфхцчџшѐѝАБВГДЃЕЖЗЅИЈКЛЉМНЊОПРСТЌУФХЦЧЏШЀЍ"),
        new("ms", "Malay", "Bahasa Melayu", "“Terima kasih atas pesanan anda!” Invois berjumlah RM1,250.00 untuk enam kerusi dan sebuah meja perlu dibayar selewat-lewatnya pada hari Khamis.", "éÉ"),
        new("mt", "Maltese", "Malti", "“Grazzi tal-ordni tiegħek!” Il-fattura ta’ €1,250.00 għal sitt siġġijiet u mejda ġdida trid titħallas sal-Ħamis; iż-żewġ kaxxi jaslu għada, u ċ-ċekk ukoll.", "ċġħżàèìòùĊĠĦŻÀÈÌÒÙ"),
        new("mn", "Mongolian", "Монгол", "«Захиалга өгсөнд баярлалаа!» Зургаан сандал, нэг ширээний 1250,00 ₮ нэхэмжлэхийг пүрэв гарагаас өмнө төлнө үү; хүргэлт үнэгүй.", Russian + "өүӨҮ"),
        new("nb", "Norwegian", "Norsk", "«Takk for bestillingen!» Regningen på 1 250,00 kr for blåbær, øl og brød må betales før påske.", "æøåéèêóòôÆØÅÉÈÊÓÒÔ"),
        new("pl", "Polish", "Polski", "„Dziękujemy za zamówienie!” Proszę zapłacić 1250,00 zł za łóżko, źródło światła i dziesięć krzeseł; są już w drodze do Poznania, a termin to koniec września.", "ąćęłńóśźżĄĆĘŁŃÓŚŹŻ"),
        new("pt", "Portuguese", "Português", "“Obrigado pela sua encomenda!” A fatura de 1.250,00 € já está paga: três peças são entregues amanhã e as outras vão à loja, com instruções.", "áâãàçéêíóôõúüÁÂÃÀÇÉÊÍÓÔÕÚÜ"),
        new("ro", "Romanian", "Română", "„Vă mulțumim pentru comandă!” Factura de 1.250,00 lei pentru șase scaune și o masă în stil țărănesc se plătește până în mai.", "ăâîșțĂÂÎȘȚ"),
        new("ru", "Russian", "Русский", "«Спасибо за ваш заказ!» Счёт на 1250,00 ₽ за шесть стульев, щётку и подъёмный стол нужно оплатить до четверга; электронный чек придёт вам на почту.", Russian),
        new("sr-Cyrl", "Serbian", "Српски", "„Хвала на поруџбини!“ Рачун од 1.250,00 дин. за шест столица, љуљашку, ђачку клупу и њихов превоз платите до четвртка; рок већ тече.", "абвгдђежзијклљмнњопрстћуфхцчџшАБВГДЂЕЖЗИЈКЛЉМНЊОПРСТЋУФХЦЧЏШ"),
        new("sr-Latn", "Serbian", "Srpski", "„Hvala na porudžbini!“ Račun od 1.250,00 din. za šest stolica, ljuljašku, đačku klupu i njihov prevoz platite do četvrtka; rok već teče.", "čćđšžČĆĐŠŽ"),
        new("sk", "Slovak", "Slovenčina", "„Ďakujeme za objednávku!“ Faktúra na 1 250,00 € za stôl, päť stoličiek a ľahkú skriňu je splatná v máji; číslo účtu nájdete nižšie.", "áäčďéíĺľňóôŕšťúýžÁÄČĎÉÍĹĽŇÓÔŔŠŤÚÝŽ"),
        new("sl", "Slovenian", "Slovenščina", "„Hvala za vaše naročilo!“ Račun za 1.250,00 € za šest stolov in žično ograjo je treba plačati do četrtka.", "čšžČŠŽ"),
        new("es", "Spanish", "Español", "«¡Gracias por su pedido!» ¿Pagará la señora Núñez la factura n.º 42 de 1.250,00 € el próximo miércoles? Aquí está el número.", "áéíñóúü¿¡ªºÁÉÍÑÓÚÜ"),
        new("sw", "Swahili", "Kiswahili", "“Asante kwa oda yako!” Ankara ya KSh 1,250.00 kwa viti sita na meza moja ilipwe kabla ya Alhamisi; bei ya ng’ombe haimo.", "’"),
        new("sv", "Swedish", "Svenska", "”Tack för din beställning!” Räkningen på 1 250,00 kr för ägg, öl och åtta påsar kaffe ska betalas före påsk.", "åäöéÅÄÖÉ"),
        new("tr", "Turkish", "Türkçe", "“Siparişiniz için teşekkür ederiz!” Altı sandalye ve bir ağaç masa için 1.250,00 ₺ tutarındaki faturayı İzmir şubemize perşembe gününe kadar ödeyiniz.", "çğıöşüâîûÇĞİÖŞÜÂÎÛ"),
        new("uk", "Ukrainian", "Українська", "«Дякуємо за ваше замовлення!» Рахунок на 1250,00 ₴ за шість стільців, ґудзики та її нове крісло слід оплатити до четверга; об’єм доставки є в додатку.", "абвгґдеєжзиіїйклмнопрстуфхцчшщьюяАБВГҐДЕЄЖЗИІЇЙКЛМНОПРСТУФХЦЧШЩЬЮЯ"),
        new("vi", "Vietnamese", "Tiếng Việt", "“Cảm ơn quý khách đã đặt hàng!” Hóa đơn 1.250.000 ₫ cho sáu chiếc ghế và một cái bàn gỗ sẽ đến hạn vào thứ Năm; phí vận chuyển được miễn.",
            "àáảãạăằắẳẵặâầấẩẫậđèéẻẽẹêềếểễệìíỉĩịòóỏõọôồốổỗộơờớởỡợùúủũụưừứửữựỳýỷỹỵÀÁẢÃẠĂẰẮẲẴẶÂẦẤẨẪẬĐÈÉẺẼẸÊỀẾỂỄỆÌÍỈĨỊÒÓỎÕỌÔỒỐỔỖỘƠỜỚỞỠỢÙÚỦŨỤƯỪỨỬỮỰỲÝỶỸỴ"),
        new("cy", "Welsh", "Cymraeg", "“Diolch am eich archeb!” Rhaid talu’r anfoneb o £1,250.00 am chwe chadair a bwrdd i’r tŷ erbyn dydd Iau; mae’r dŵr a’r gwres yn y pris.", "âêîôûŵŷáéíóúẃýäëïöüẅÿàèìòùẁỳÂÊÎÔÛŴŶÁÉÍÓÚẂÝÄËÏÖÜẄŸÀÈÌÒÙẀỲ"),
        new("zu", "Zulu", "isiZulu", "“Siyabonga nge-oda yakho!” I-invoyisi ka-R1 250.00 yezihlalo eziyisithupha netafula kufanele ikhokhwe ngaphambi koLwesine.", "’"),
    ];
}
