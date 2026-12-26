using MSignEmulator.Contracts;
using MSignEmulator.Data;
using MSignEmulator.Signing;

namespace MSignEmulator;

/// <summary>Everything a person can read, in the three languages of MSign.</summary>
public sealed record Texts
{
    public required string Language { get; init; }
    public required string Banner { get; init; }
    public required string SignTitle { get; init; }
    public required string RequestedBy { get; init; }
    public required string Reason { get; init; }
    public required string Documents { get; init; }
    public required string Document { get; init; }
    public required string ExpectedSigner { get; init; }
    public required string OnBehalfOf { get; init; }
    public required string QuickTitle { get; init; }
    public required string Signer { get; init; }
    public required string Sign { get; init; }
    public required string Refuse { get; init; }
    public required string Expire { get; init; }
    public required string OtherOutcomes { get; init; }
    public required string MobileTitle { get; init; }
    public required string Phone { get; init; }
    public required string Continue { get; init; }
    public required string BadIdnp { get; init; }
    public required string BadPhone { get; init; }
    public required string CodeTitle { get; init; }
    public required string CodeHint { get; init; }
    public required string Back { get; init; }
    public required string PhoneTitle { get; init; }
    public required string PhoneQuestion { get; init; }
    public required string Pin { get; init; }
    public required string PinHint { get; init; }
    public required string Accept { get; init; }
    public required string Decline { get; init; }
    public required string WrongPinLeft { get; init; }
    public required string Success { get; init; }
    public required string Returning { get; init; }
    public required string Failed { get; init; }
    public required string Cancelled { get; init; }
    public required string WrongPin { get; init; }
    public required string SignerMismatch { get; init; }
    public required string Expired { get; init; }
    public required string ExpiredHint { get; init; }
    public required string NoReturn { get; init; }
    public required string NotFound { get; init; }
    public required string NotFoundHint { get; init; }
    public required string BadReturnUrl { get; init; }
    public required string BadReturnUrlHint { get; init; }

    public required string Valid { get; init; }
    public required string Invalid { get; init; }
    public required string Untrusted { get; init; }
    public required string Unsigned { get; init; }

    public static IReadOnlyList<Texts> All => [Ro, Ru, En];

    public static string? Supported(string? language) =>
        All.FirstOrDefault(t => t.Language.Equals(language, StringComparison.OrdinalIgnoreCase))?.Language;

    public static Texts For(string? language) => All.FirstOrDefault(t => t.Language == language) ?? Ro;

    /// <summary>Why the request ended without a signature; null for other statuses.</summary>
    public string? Outcome(SignRequestEntity request) => request switch
    {
        { Status: SignStatus.Expired } => Expired,
        { Status: SignStatus.Failure, FailureReason: FailureReason.WrongPin } => WrongPin,
        { Status: SignStatus.Failure, FailureReason: FailureReason.SignerMismatch } => SignerMismatch,
        { Status: SignStatus.Failure } => Cancelled,
        _ => null,
    };

    /// <summary>One message for all signatures of a document; the worst one decides.</summary>
    public string Verification(IReadOnlyCollection<VerifiedSignature> signatures) =>
        signatures.Count == 0 ? Unsigned
        : signatures.Any(s => s.Validity == Validity.Invalid) ? Invalid
        : signatures.Any(s => s.Validity == Validity.Untrusted) ? Untrusted
        : Valid;

    private static readonly Texts Ro = new()
    {
        Language = "ro",
        Banner = "Emulator de test. Semnăturile nu au valoare juridică.",
        SignTitle = "Semnarea documentelor",
        RequestedBy = "Solicitat de",
        Reason = "Motivul semnării",
        Documents = "Documente",
        Document = "Document",
        ExpectedSigner = "Semnatar așteptat",
        OnBehalfOf = "în numele",
        QuickTitle = "Semnare rapidă",
        Signer = "Persoana de test",
        Sign = "Semnează",
        Refuse = "Refuză",
        Expire = "Marchează ca expirată",
        OtherOutcomes = "Alte rezultate",
        MobileTitle = "Semnătură mobilă",
        Phone = "Număr de telefon",
        Continue = "Continuă",
        BadIdnp = "IDNP-ul trebuie să conțină 13 cifre.",
        BadPhone = "Introduceți numărul de telefon, de exemplu 069123456.",
        CodeTitle = "Cod de verificare",
        CodeHint = "Comparați codul cu cel de pe telefon, apoi confirmați pe telefon.",
        Back = "Alege altă metodă",
        PhoneTitle = "Telefon emulat",
        PhoneQuestion = "Semnați? Cod de verificare:",
        Pin = "PIN",
        PinHint = "PIN de test:",
        Accept = "Acceptă",
        Decline = "Respinge",
        WrongPinLeft = "PIN greșit. Încercări rămase:",
        Success = "Documentele au fost semnate",
        Returning = "Reveniți la serviciul care a solicitat semnătura.",
        Failed = "Semnarea nu a reușit",
        Cancelled = "Semnarea a fost refuzată de utilizator.",
        WrongPin = "PIN-ul a fost introdus greșit de prea multe ori.",
        SignerMismatch = "Semnatarul nu corespunde persoanei așteptate.",
        Expired = "Cererea de semnare a expirat.",
        ExpiredHint = "Reveniți la serviciu și începeți din nou semnarea.",
        NoReturn = "Serviciul nu a transmis adresa de revenire.",
        NotFound = "Cererea de semnare nu a fost găsită",
        NotFoundHint = "Verificați RequestID primit de la PostSignRequest.",
        BadReturnUrl = "Parametrul ReturnUrl lipsește sau este greșit",
        BadReturnUrlHint = "Transmiteți o adresă absolută care începe cu https:// sau http://.",
        Valid = "Semnătura este validă",
        Invalid = "Semnătura nu este validă",
        Untrusted = "Certificatul semnatarului nu a fost emis de acest emulator",
        Unsigned = "Documentul nu conține semnături",
    };

    private static readonly Texts Ru = new()
    {
        Language = "ru",
        Banner = "Тестовый эмулятор. Подписи не имеют юридической силы.",
        SignTitle = "Подписание документов",
        RequestedBy = "Запросила система",
        Reason = "Причина подписания",
        Documents = "Документы",
        Document = "Документ",
        ExpectedSigner = "Ожидаемый подписант",
        OnBehalfOf = "от имени",
        QuickTitle = "Быстрая подпись",
        Signer = "Тестовый человек",
        Sign = "Подписать",
        Refuse = "Отказать",
        Expire = "Просрочить",
        OtherOutcomes = "Другие исходы",
        MobileTitle = "Мобильная подпись",
        Phone = "Номер телефона",
        Continue = "Продолжить",
        BadIdnp = "IDNP должен состоять из 13 цифр.",
        BadPhone = "Введите номер телефона, например 069123456.",
        CodeTitle = "Проверочный код",
        CodeHint = "Сравните код с кодом на телефоне и подтвердите подпись на телефоне.",
        Back = "Выбрать другой способ",
        PhoneTitle = "Эмуляция телефона",
        PhoneQuestion = "Подписать? Проверочный код:",
        Pin = "PIN",
        PinHint = "Тестовый PIN:",
        Accept = "Принять",
        Decline = "Отклонить",
        WrongPinLeft = "Неверный PIN. Осталось попыток:",
        Success = "Документы подписаны",
        Returning = "Вернитесь в сервис, который запросил подпись.",
        Failed = "Подписать не удалось",
        Cancelled = "Пользователь отказался от подписи.",
        WrongPin = "PIN слишком много раз введён неверно.",
        SignerMismatch = "Подписант не совпадает с ожидаемым человеком.",
        Expired = "Срок запроса на подпись истёк.",
        ExpiredHint = "Вернитесь в сервис и начните подписание заново.",
        NoReturn = "Сервис не передал адрес возврата.",
        NotFound = "Запрос на подпись не найден",
        NotFoundHint = "Проверьте RequestID, полученный от PostSignRequest.",
        BadReturnUrl = "Параметр ReturnUrl не передан или неверен",
        BadReturnUrlHint = "Передайте полный адрес, который начинается с https:// или http://.",
        Valid = "Подпись действительна",
        Invalid = "Подпись недействительна",
        Untrusted = "Сертификат подписанта выдан не этим эмулятором",
        Unsigned = "В документе нет подписей",
    };

    private static readonly Texts En = new()
    {
        Language = "en",
        Banner = "Test emulator. Signatures have no legal value.",
        SignTitle = "Sign documents",
        RequestedBy = "Requested by",
        Reason = "Reason for signing",
        Documents = "Documents",
        Document = "Document",
        ExpectedSigner = "Expected signer",
        OnBehalfOf = "on behalf of",
        QuickTitle = "Quick signature",
        Signer = "Test person",
        Sign = "Sign",
        Refuse = "Refuse",
        Expire = "Mark as expired",
        OtherOutcomes = "Other outcomes",
        MobileTitle = "Mobile signature",
        Phone = "Phone number",
        Continue = "Continue",
        BadIdnp = "The IDNP must have 13 digits.",
        BadPhone = "Enter a phone number, for example 069123456.",
        CodeTitle = "Verification code",
        CodeHint = "Compare the code with the one on the phone, then confirm on the phone.",
        Back = "Choose another method",
        PhoneTitle = "Emulated phone",
        PhoneQuestion = "Sign? Verification code:",
        Pin = "PIN",
        PinHint = "Test PIN:",
        Accept = "Accept",
        Decline = "Decline",
        WrongPinLeft = "Wrong PIN. Attempts left:",
        Success = "The documents are signed",
        Returning = "Return to the service that requested the signature.",
        Failed = "The documents were not signed",
        Cancelled = "The user refused to sign.",
        WrongPin = "A wrong PIN was entered too many times.",
        SignerMismatch = "The signer is not the expected person.",
        Expired = "The sign request has expired.",
        ExpiredHint = "Return to the service and start signing again.",
        NoReturn = "The service did not provide a return address.",
        NotFound = "Sign request not found",
        NotFoundHint = "Check the RequestID received from PostSignRequest.",
        BadReturnUrl = "The ReturnUrl parameter is missing or invalid",
        BadReturnUrlHint = "Provide an absolute address that starts with https:// or http://.",
        Valid = "The signature is valid",
        Invalid = "The signature is not valid",
        Untrusted = "The signer's certificate was not issued by this emulator",
        Unsigned = "The document has no signatures",
    };
}
