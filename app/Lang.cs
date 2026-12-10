namespace YtClient;

public sealed record LangInfo(string Code, string Name);
public sealed record CountryInfo(string Code, string Name);
public sealed record FinishText(string Title, string Body, string Soon, string Donate, string Start);

public static class Lang
{
    /// <summary>Your Ko-fi page. Leave empty until it exists: the setup screen then says "link coming soon".</summary>
    public const string KoFiUrl = "";

    public static readonly LangInfo[] All =
    {
        new("en", "English"), new("vi", "Ti\u1ebfng Vi\u1ec7t"), new("es", "Espa\u00f1ol"), new("fr", "Fran\u00e7ais"),
        new("de", "Deutsch"), new("pt", "Portugu\u00eas"), new("ru", "\u0420\u0443\u0441\u0441\u043a\u0438\u0439"),
        new("ja", "\u65e5\u672c\u8a9e"), new("ko", "\ud55c\uad6d\uc5b4"), new("zh", "\u4e2d\u6587 (\u7b80\u4f53)"),
        new("id", "Bahasa Indonesia"), new("th", "\u0e44\u0e17\u0e22"),
    };

    public static readonly CountryInfo[] Countries =
    {
        new("", "None"), new("VN", "Vietnam"), new("US", "United States"), new("GB", "United Kingdom"),
        new("JP", "Japan"), new("KR", "South Korea"), new("DE", "Germany"), new("FR", "France"),
        new("ES", "Spain"), new("PT", "Portugal"), new("BR", "Brazil"), new("IN", "India"),
        new("ID", "Indonesia"), new("TH", "Thailand"), new("RU", "Russia"), new("AU", "Australia"),
        new("CA", "Canada"), new("MX", "Mexico"), new("SG", "Singapore"), new("PH", "Philippines"),
        new("TW", "Taiwan"), new("HK", "Hong Kong"),
    };

    // {link} is replaced by KoFiUrl, or by "Soon" while the link is empty.
    static readonly Dictionary<string, FinishText> Finish = new()
    {
        ["en"] = new("You\u2019re all set", "Before you go, if you can support me for a Claude Pro, please donate at {link}. Thank you for trying my app", "(link coming soon)", "Open Ko-fi", "Start watching"),
        ["vi"] = new("B\u1ea1n \u0111\u00e3 s\u1eb5n s\u00e0ng", "Tr\u01b0\u1edbc khi b\u1ea1n \u0111i, n\u1ebfu b\u1ea1n c\u00f3 th\u1ec3 \u1ee7ng h\u1ed9 m\u00ecnh m\u1ed9t g\u00f3i Claude Pro, h\u00e3y donate t\u1ea1i {link}. C\u1ea3m \u01a1n b\u1ea1n \u0111\u00e3 d\u00f9ng th\u1eed \u1ee9ng d\u1ee5ng c\u1ee7a m\u00ecnh", "(li\u00ean k\u1ebft s\u1ebd c\u00f3 s\u1edbm)", "M\u1edf Ko-fi", "B\u1eaft \u0111\u1ea7u xem"),
        ["es"] = new("Todo listo", "Antes de irte, si puedes apoyarme con un Claude Pro, dona en {link}. Gracias por probar mi aplicaci\u00f3n", "(enlace pr\u00f3ximamente)", "Abrir Ko-fi", "Empezar a ver"),
        ["fr"] = new("Tout est pr\u00eat", "Avant de partir, si vous pouvez me soutenir pour un abonnement Claude Pro, faites un don sur {link}. Merci d\u2019essayer mon application", "(lien bient\u00f4t disponible)", "Ouvrir Ko-fi", "Commencer \u00e0 regarder"),
        ["de"] = new("Alles bereit", "Bevor du gehst: Wenn du mich bei einem Claude-Pro-Abo unterst\u00fctzen m\u00f6chtest, spende bitte unter {link}. Danke, dass du meine App ausprobierst", "(Link folgt bald)", "Ko-fi \u00f6ffnen", "Jetzt ansehen"),
        ["pt"] = new("Tudo pronto", "Antes de sair, se puder me apoiar com um Claude Pro, doe em {link}. Obrigado por experimentar meu aplicativo", "(link em breve)", "Abrir Ko-fi", "Come\u00e7ar a assistir"),
        ["ru"] = new("\u0412\u0441\u0451 \u0433\u043e\u0442\u043e\u0432\u043e", "\u041f\u0440\u0435\u0436\u0434\u0435 \u0447\u0435\u043c \u0443\u0439\u0442\u0438: \u0435\u0441\u043b\u0438 \u0432\u044b \u043c\u043e\u0436\u0435\u0442\u0435 \u043f\u043e\u0434\u0434\u0435\u0440\u0436\u0430\u0442\u044c \u043c\u0435\u043d\u044f \u043d\u0430 \u043f\u043e\u0434\u043f\u0438\u0441\u043a\u0443 Claude Pro, \u043f\u043e\u0436\u0435\u0440\u0442\u0432\u0443\u0439\u0442\u0435 \u0437\u0434\u0435\u0441\u044c: {link}. \u0421\u043f\u0430\u0441\u0438\u0431\u043e, \u0447\u0442\u043e \u043f\u043e\u043f\u0440\u043e\u0431\u043e\u0432\u0430\u043b\u0438 \u043c\u043e\u0451 \u043f\u0440\u0438\u043b\u043e\u0436\u0435\u043d\u0438\u0435", "(\u0441\u0441\u044b\u043b\u043a\u0430 \u0441\u043a\u043e\u0440\u043e \u043f\u043e\u044f\u0432\u0438\u0442\u0441\u044f)", "\u041e\u0442\u043a\u0440\u044b\u0442\u044c Ko-fi", "\u041d\u0430\u0447\u0430\u0442\u044c \u043f\u0440\u043e\u0441\u043c\u043e\u0442\u0440"),
        ["ja"] = new("\u6e96\u5099\u304c\u6574\u3044\u307e\u3057\u305f", "\u6700\u5f8c\u306b\u3001Claude Pro \u306e\u8cfc\u8aad\u3092\u5fdc\u63f4\u3057\u3066\u3044\u305f\u3060\u3051\u308b\u65b9\u306f\u3001{link} \u304b\u3089\u5bc4\u4ed8\u3092\u304a\u9858\u3044\u3057\u307e\u3059\u3002\u30a2\u30d7\u30ea\u3092\u304a\u8a66\u3057\u3044\u305f\u3060\u304d\u3042\u308a\u304c\u3068\u3046\u3054\u3056\u3044\u307e\u3059", "(\u30ea\u30f3\u30af\u306f\u8fd1\u65e5\u516c\u958b)", "Ko-fi \u3092\u958b\u304f", "\u8996\u8074\u3092\u958b\u59cb"),
        ["ko"] = new("\uc900\ube44\uac00 \ub05d\ub0ac\uc5b4\uc694", "\ub5a0\ub098\uae30 \uc804\uc5d0, Claude Pro \uad6c\ub3c5\uc744 \ud6c4\uc6d0\ud574 \uc8fc\uc2e4 \uc218 \uc788\ub2e4\uba74 {link} \uc5d0\uc11c \ud6c4\uc6d0\ud574 \uc8fc\uc138\uc694. \uc81c \uc571\uc744 \uc0ac\uc6a9\ud574 \uc8fc\uc154\uc11c \uac10\uc0ac\ud569\ub2c8\ub2e4", "(\ub9c1\ud06c \uc900\ube44 \uc911)", "Ko-fi \uc5f4\uae30", "\uc2dc\uccad \uc2dc\uc791"),
        ["zh"] = new("\u4e00\u5207\u5c31\u7eea", "\u79bb\u5f00\u4e4b\u524d\uff0c\u5982\u679c\u4f60\u613f\u610f\u652f\u6301\u6211\u8ba2\u9605 Claude Pro\uff0c\u8bf7\u5728 {link} \u6350\u8d60\u3002\u611f\u8c22\u4f60\u8bd5\u7528\u6211\u7684\u5e94\u7528", "\uff08\u94fe\u63a5\u5373\u5c06\u63a8\u51fa\uff09", "\u6253\u5f00 Ko-fi", "\u5f00\u59cb\u89c2\u770b"),
        ["id"] = new("Semua sudah siap", "Sebelum pergi, jika kamu bisa mendukung saya untuk berlangganan Claude Pro, silakan donasi di {link}. Terima kasih sudah mencoba aplikasi saya", "(tautan segera hadir)", "Buka Ko-fi", "Mulai menonton"),
        ["th"] = new("\u0e1e\u0e23\u0e49\u0e2d\u0e21\u0e41\u0e25\u0e49\u0e27", "\u0e01\u0e48\u0e2d\u0e19\u0e44\u0e1b \u0e16\u0e49\u0e32\u0e04\u0e38\u0e13\u0e2a\u0e32\u0e21\u0e32\u0e23\u0e16\u0e2a\u0e19\u0e31\u0e1a\u0e2a\u0e19\u0e38\u0e19\u0e04\u0e48\u0e32\u0e2a\u0e21\u0e32\u0e0a\u0e34\u0e01 Claude Pro \u0e02\u0e2d\u0e07\u0e09\u0e31\u0e19\u0e44\u0e14\u0e49 \u0e42\u0e1b\u0e23\u0e14\u0e1a\u0e23\u0e34\u0e08\u0e32\u0e04\u0e17\u0e35\u0e48 {link} \u0e02\u0e2d\u0e1a\u0e04\u0e38\u0e13\u0e17\u0e35\u0e48\u0e25\u0e2d\u0e07\u0e43\u0e0a\u0e49\u0e41\u0e2d\u0e1b\u0e02\u0e2d\u0e07\u0e09\u0e31\u0e19", "(\u0e25\u0e34\u0e07\u0e01\u0e4c\u0e40\u0e23\u0e47\u0e27\u0e46 \u0e19\u0e35\u0e49)", "\u0e40\u0e1b\u0e34\u0e14 Ko-fi", "\u0e40\u0e23\u0e34\u0e48\u0e21\u0e14\u0e39"),
    };

    public static FinishText FinishFor(string code) =>
        Finish.TryGetValue(code, out var f) ? f : Finish["en"];
}
