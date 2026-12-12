namespace MichiPey.Domain.Common;

/// <summary>Stable error codes raised by the domain. The API returns them in <c>ProblemDetails.code</c>.</summary>
public static class DomainErrors
{
    /// <summary>Amount is zero, negative or has more than two decimals.</summary>
    public const string InvalidAmount = "INVALID_AMOUNT";

    /// <summary>Currency is not supported (only MXN).</summary>
    public const string UnsupportedCurrency = "UNSUPPORTED_CURRENCY";

    /// <summary>Fewer than one or more than twenty participants.</summary>
    public const string InvalidParticipantCount = "INVALID_PARTICIPANT_COUNT";

    /// <summary>A share is below the minimum allowed for the group size.</summary>
    public const string ShareBelowMinimum = "SHARE_BELOW_MINIMUM";

    /// <summary>Custom shares do not add up to the total.</summary>
    public const string SharesDoNotMatchTotal = "SHARES_DO_NOT_MATCH_TOTAL";

    /// <summary>The split method and the participant data do not agree.</summary>
    public const string InvalidSplitInput = "INVALID_SPLIT_INPUT";

    /// <summary>Title or label is empty or too long.</summary>
    public const string InvalidText = "INVALID_TEXT";

    /// <summary>The bill is not open (settled, cancelled or closed).</summary>
    public const string BillNotOpen = "BILL_NOT_OPEN";

    /// <summary>The bill already has payments and cannot be cancelled.</summary>
    public const string BillHasPayments = "BILL_HAS_PAYMENTS";

    /// <summary>Nobody has paid yet: the bill is cancelled, not closed.</summary>
    public const string BillHasNoPayments = "BILL_HAS_NO_PAYMENTS";

    /// <summary>The participant does not belong to the bill.</summary>
    public const string ParticipantNotFound = "PARTICIPANT_NOT_FOUND";

    /// <summary>The participant already paid.</summary>
    public const string ParticipantAlreadyPaid = "PARTICIPANT_ALREADY_PAID";

    /// <summary>A new QR was requested before the minimum interval since the previous one.</summary>
    public const string QrRequestedTooSoon = "QR_REQUESTED_TOO_SOON";

    /// <summary>The QR attempt is not active and cannot change state.</summary>
    public const string QrAttemptNotActive = "QR_ATTEMPT_NOT_ACTIVE";

    /// <summary>The Pey reference number is not one to seven digits.</summary>
    public const string InvalidNumRef = "INVALID_NUM_REF";

    /// <summary>The e-mail address is not valid.</summary>
    public const string InvalidEmail = "INVALID_EMAIL";

    /// <summary>The password does not meet the policy (12 to 128 characters, no line breaks or tabs).</summary>
    public const string WeakPassword = "WEAK_PASSWORD";

    /// <summary>The privacy notice and terms were not accepted.</summary>
    public const string TermsNotAccepted = "TERMS_NOT_ACCEPTED";

    /// <summary>Another staff user already has this e-mail address.</summary>
    public const string EmailAlreadyInUse = "EMAIL_ALREADY_IN_USE";

    /// <summary>The current password is missing or wrong (required to change the e-mail address).</summary>
    public const string InvalidCurrentPassword = "INVALID_CURRENT_PASSWORD";

    /// <summary>The new e-mail address is the one the user already has.</summary>
    public const string EmailUnchanged = "EMAIL_UNCHANGED";

    /// <summary>The user has not accepted the terms and privacy notice; only the profile and accepting them are allowed.</summary>
    public const string TermsAcceptanceRequired = "TERMS_ACCEPTANCE_REQUIRED";

    /// <summary>Too many wrong passwords from this phone or for this e-mail; wait and try again.</summary>
    public const string LoginTemporarilyLocked = "LOGIN_TEMPORARILY_LOCKED";
}
