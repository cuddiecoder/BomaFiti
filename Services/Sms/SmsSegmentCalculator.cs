using System;
using System.Text;

namespace BomaFiti.Services.Sms
{
    /// <summary>
    /// The encoding an SMS will be transmitted with. Determines how many
    /// characters fit in a single billable segment.
    /// </summary>
    public enum SmsEncoding
    {
        /// <summary>Standard GSM 03.38 7-bit alphabet. 160 chars per single segment.</summary>
        Gsm7 = 0,

        /// <summary>UCS-2 / Unicode. Required for any character outside GSM 03.38 - emoji, most non-Latin scripts, certain punctuation. Only 70 chars per single segment.</summary>
        Unicode = 1
    }

    /// <summary>
    /// The billable shape of a message: which encoding it needs and how
    /// many segments (= units) it will cost per recipient.
    /// </summary>
    public record SmsSegmentInfo(
        SmsEncoding Encoding,
        int CharacterCount,
        int SegmentCount,
        int CharactersRemainingInSegment);

    /// <summary>
    /// Works out how many billable SMS segments a message body will occupy.
    ///
    /// WHY THIS MATTERS FINANCIALLY:
    /// Advanta's send API returns a message ID but no cost information, so
    /// Trustline must compute consumption itself before deducting units from
    /// a company's balance. If this calculation is wrong, every single send
    /// is billed wrong - so the segmentation rules are implemented explicitly
    /// here rather than approximated with a naive length/160.
    ///
    /// THE RULES (GSM 03.38 / 3GPP TS 23.038):
    ///
    /// 1. If every character is in the GSM 7-bit alphabet, the message uses
    ///    GSM-7. A SINGLE segment holds 160 characters.
    ///
    /// 2. If ANY character falls outside that alphabet (emoji, curly quotes
    ///    pasted from Word, most accented or non-Latin characters), the
    ///    WHOLE message must switch to Unicode, where a single segment holds
    ///    only 70 characters. One stray character can therefore more than
    ///    double the cost of a message - which is why the UI must show users
    ///    the segment count before they send.
    ///
    /// 3. Multi-part messages carry a concatenation header in each part,
    ///    which eats into the payload. So the per-segment capacity DROPS
    ///    once a message spans multiple segments: 153 chars (GSM-7) or
    ///    67 chars (Unicode) per part - not the 160/70 of a single segment.
    ///    Ignoring this is the most common SMS billing bug.
    ///
    /// 4. Certain GSM-7 characters ( ^ { } [ ] ~ \ | and the euro sign )
    ///    are "extended" - they are encoded as two characters and therefore
    ///    count double toward the limit.
    ///
    /// Note on emoji: C# string.Length counts UTF-16 code units, so an
    /// emoji (a surrogate pair) correctly counts as 2 characters against
    /// the Unicode budget - which matches how UCS-2 actually bills it.
    /// </summary>
    public static class SmsSegmentCalculator
    {
        // Single-segment capacities.
        private const int Gsm7SingleSegmentLimit = 160;
        private const int UnicodeSingleSegmentLimit = 70;

        // Reduced capacities once a message is split, due to the
        // concatenation (UDH) header occupying part of each segment.
        private const int Gsm7MultiSegmentLimit = 153;
        private const int UnicodeMultiSegmentLimit = 67;

        /// <summary>
        /// The GSM 03.38 basic character set. Any character not in this set
        /// (and not in the extension set below) forces the entire message
        /// to Unicode.
        /// </summary>
        private const string Gsm7BasicSet =
            "@£$¥èéùìòÇ\nØø\rÅåΔ_ΦΓΛΩΠΨΣΘΞÆæßÉ !\"#¤%&'()*+,-./0123456789:;<=>?" +
            "¡ABCDEFGHIJKLMNOPQRSTUVWXYZÄÖÑÜ§¿abcdefghijklmnopqrstuvwxyzäöñüà";

        /// <summary>
        /// GSM 03.38 extension characters. These ARE sendable as GSM-7 but
        /// each consumes TWO character slots rather than one, because they
        /// are transmitted as an escape sequence.
        /// </summary>
        private const string Gsm7ExtendedSet = "^{}\\[~]|€";

        /// <summary>
        /// Calculates the billable segmentation of a message body.
        /// </summary>
        /// <param name="message">The message text. Null/empty is treated as zero-length.</param>
        public static SmsSegmentInfo Calculate(string? message)
        {
            message ??= string.Empty;

            var encoding = DetermineEncoding(message);
            var charCount = CountBillableCharacters(message, encoding);

            // An empty message is still one segment - you cannot send
            // "zero segments", and treating it as 0 would let a bug
            // silently send messages for free.
            if (charCount == 0)
            {
                var emptyLimit = encoding == SmsEncoding.Gsm7
                    ? Gsm7SingleSegmentLimit
                    : UnicodeSingleSegmentLimit;
                return new SmsSegmentInfo(encoding, 0, 1, emptyLimit);
            }

            var singleLimit = encoding == SmsEncoding.Gsm7
                ? Gsm7SingleSegmentLimit
                : UnicodeSingleSegmentLimit;

            // Fits in one segment - no concatenation header needed, so the
            // full single-segment capacity applies.
            if (charCount <= singleLimit)
            {
                return new SmsSegmentInfo(encoding, charCount, 1, singleLimit - charCount);
            }

            // Multi-segment: every part now carries the header, so the
            // REDUCED per-part capacity applies to the whole message,
            // not just the parts after the first (see rule 3 above).
            var multiLimit = encoding == SmsEncoding.Gsm7
                ? Gsm7MultiSegmentLimit
                : UnicodeMultiSegmentLimit;

            var segments = (int)Math.Ceiling((double)charCount / multiLimit);
            var usedInLastSegment = charCount % multiLimit;
            var remaining = usedInLastSegment == 0 ? 0 : multiLimit - usedInLastSegment;

            return new SmsSegmentInfo(encoding, charCount, segments, remaining);
        }

        /// <summary>
        /// Total units a message costs across a number of recipients.
        /// Each recipient is billed the full segment count independently.
        /// </summary>
        public static int CalculateTotalUnits(string? message, int recipientCount)
        {
            if (recipientCount <= 0) return 0;
            return Calculate(message).SegmentCount * recipientCount;
        }

        /// <summary>
        /// Unicode is required if even ONE character falls outside the GSM
        /// alphabet - the encoding applies to the whole message, it cannot
        /// be mixed per-character.
        /// </summary>
        private static SmsEncoding DetermineEncoding(string message)
        {
            foreach (var c in message)
            {
                if (Gsm7BasicSet.IndexOf(c) < 0 && Gsm7ExtendedSet.IndexOf(c) < 0)
                {
                    return SmsEncoding.Unicode;
                }
            }
            return SmsEncoding.Gsm7;
        }

        /// <summary>
        /// Counts characters as the network will bill them. Under GSM-7,
        /// extension characters count as two (rule 4). Under Unicode every
        /// character counts as one UTF-16 code unit.
        /// </summary>
        private static int CountBillableCharacters(string message, SmsEncoding encoding)
        {
            if (encoding == SmsEncoding.Unicode)
            {
                return message.Length;
            }

            var count = 0;
            foreach (var c in message)
            {
                count += Gsm7ExtendedSet.IndexOf(c) >= 0 ? 2 : 1;
            }
            return count;
        }
    }
}