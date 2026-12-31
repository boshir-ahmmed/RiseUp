using RiseUp.Entities.Common;
using RiseUp.Facade.Common;

namespace RiseUp.Facade.Assistance;

internal static partial class GuideCatalog
{
    // The steps, buttons and limits come from Views/Funding and docs/FUNDING_SANDBOX.md. Update both together.
    // Every step is a practice run, so each guide that mentions a payment says that no real money moves.
    private static IEnumerable<GuideTopic> Funding(Actor a)
    {
        var investor = a.IsInvestor;
        if (a.IsAdmin(AdminRole.FinanceAdmin))
        {
            yield return new("fund-review", "funding review|review queue|finance review|assign to me|ফান্ডিং রিভিউ",
                "Open Funding review, choose a case and select Assign to me. Compare the investor’s transfer proof with the founder’s credit evidence. You can match them, ask either side for a correction or place the case on hold. This is a practice area. No real money moves.",
                "Funding review খুলে একটি কেস বেছে Assign to me চাপুন। বিনিয়োগকারীর পাঠানোর প্রমাণ আর প্রতিষ্ঠাতার জমার প্রমাণ মিলিয়ে দেখুন। মিললে নিশ্চিত করুন, না মিললে সংশোধন চান বা কেসটি স্থগিত রাখুন। এটি অনুশীলনের জায়গা, আসল টাকা লেনদেন হয় না।",
                new GuideLink("Funding review", "/funding"));
            yield break;
        }
        if (!a.IsFounder && !investor) yield break;

        yield return new("fund-home", "funding dashboard|funding activity|funding page|funding progress|funding steps|incoming funding|my portfolio|funding history|ফান্ডিং ড্যাশবোর্ড|ফান্ডিং পেজ|ফান্ডিং এর ধাপ|simulation|practice area|real money move|actual cash",
            "Open Funding activity from the sidebar. It shows your totals, whose turn it is and every case. Each case has five steps: Offer, Accept, Transfer, Receive, then Verify and confirm. This is a practice area. No real money moves.",
            "সাইডবার থেকে Funding activity খুলুন। সেখানে মোট হিসাব, এখন কার পালা আর সব কেস দেখা যায়। প্রতিটি কেসে পাঁচটি ধাপ: Offer, Accept, Transfer, Receive এবং Verify and confirm। এটি অনুশীলনের জায়গা, আসল টাকা লেনদেন হয় না।",
            new("Funding activity", "/funding"), new("Your turn", "/funding?tab=action"));
        yield return new("fund-offer", "start funding|make an offer|funding offer|accept the offer|accept an offer|funding terms|decline terms|অফার|প্রস্তাবের শর্ত|offer|propose|investment offer|offer pathabo|offer dibo",
            investor
                ? "In Funding activity, find the startup under Make an offer and choose Start funding. Enter the type, round and amount, then select Send for founder review. You must be connected first. The next step opens when the founder accepts. This is practice only, so use fictional details."
                : "The investor makes the offer. When one arrives, open Funding activity and go to Your turn. Check the amount and terms, then choose Confirm terms or Decline terms. Payment can start once your business checks are verified. This is practice only.",
            investor
                ? "Funding activity-তে Make an offer অংশে স্টার্টআপটি খুঁজে Start funding চাপুন। ধরন, রাউন্ড ও টাকার পরিমাণ লিখে Send for founder review দিন। আগে দুজনের সংযোগ থাকতে হবে। প্রতিষ্ঠাতা রাজি হলে পরের ধাপ খুলবে। এটি শুধু অনুশীলন, তাই কাল্পনিক তথ্য দিন।"
                : "প্রস্তাব দেন বিনিয়োগকারী। প্রস্তাব এলে Funding activity খুলে Your turn দেখুন। টাকার পরিমাণ ও শর্ত মিলিয়ে Confirm terms বা Decline terms চাপুন। আপনার ব্যবসার যাচাই শেষ হলে টাকা পাঠানোর ধাপ শুরু হতে পারে। এটি শুধু অনুশীলন।",
            investor
                ? [new("Make an offer", "/funding#connections"), new("Connected", "/discover/connected")]
                : [new("Your turn", "/funding?tab=action"), new("Business verification", "/profile-evidence")]);
        yield return new("fund-proof", "deposit evidence|deposit proof|deposit slip|transfer proof|transfer receipt|payment proof|payment evidence|credit evidence|credit advice|bank receipt|bank instructions|proof of payment|জমার প্রমাণ|লেনদেনের প্রমাণ|ব্যাংকের রসিদ|taka pathanor proof|টাকা জমা হওয়ার|joma hoyeche|upload the receipt|attach the receipt",
            investor
                ? "Open your case in Funding activity. After the founder accepts, choose the test checkout or View bank instructions. For a bank transfer, add the fictional receipt under transfer proof as a PDF up to 5 MB. The founder then uploads the deposit evidence. Never send real money or real bank details."
                : "Open the case in Funding activity. After the investor submits a transfer, check the incoming credit and upload your deposit evidence there as a PDF up to 5 MB, then select Submit credit evidence. If the money is missing or different, report a problem. Use fictional details only.",
            investor
                ? "Funding activity-তে আপনার কেসটি খুলুন। প্রতিষ্ঠাতা রাজি হওয়ার পর test checkout বা View bank instructions বেছে নিন। ব্যাংক ট্রান্সফারে কাল্পনিক রসিদটি সর্বোচ্চ ৫ MB-র PDF হিসেবে দিন। এরপর প্রতিষ্ঠাতা জমার প্রমাণ দেবেন। আসল টাকা বা আসল ব্যাংকের তথ্য কখনো দেবেন না।"
                : "Funding activity-তে কেসটি খুলুন। বিনিয়োগকারী টাকা পাঠানোর প্রমাণ দিলে জমা মিলিয়ে দেখুন। সেখানেই জমার প্রমাণ সর্বোচ্চ ৫ MB-র PDF হিসেবে দিয়ে Submit credit evidence চাপুন। টাকা না এলে বা কম এলে সমস্যা জানান। শুধু কাল্পনিক তথ্য দিন।",
            new GuideLink("Funding activity", "/funding#cases"));
        yield return new("fund-confirm", "funding confirmed|confirm the total|final confirmation|finance reviewer|finance team|waiting for finance|চূড়ান্ত নিশ্চিত|finance do|who compares|who checks|after i upload|uploaded the receipt what|verify my receipt|check my receipt|প্রমাণ মিললে",
            "After both proofs are in, a Finance reviewer compares them. If they match, the investor approves the new total and then the founder confirms the same total. Until both agree, it is not counted. Open Waiting to see who acts next. No real money moves.",
            "দুই পক্ষের প্রমাণ জমা হলে Finance-এর একজন পর্যালোচক মিলিয়ে দেখেন। মিললে আগে বিনিয়োগকারী নতুন মোট অনুমোদন করেন, তারপর প্রতিষ্ঠাতা একই মোট নিশ্চিত করেন। দুজন রাজি না হওয়া পর্যন্ত তা গণনায় আসে না। এখন কার পালা জানতে Waiting খুলুন। আসল টাকা লেনদেন হয় না।",
            new("Your turn", "/funding?tab=action"), new("Waiting", "/funding?tab=waiting"));
        yield return new("fund-statement", "investment statement|funding statement|print statement|statement|statements|funding report|acknowledgment|স্টেটমেন্ট|বিবরণী|excel|এক্সেল|funding records|as a pdf",
            "Open your funding statement and print it or save it as a PDF. In Funding activity, Export has an Excel option with the same list. A confirmed case also has its own acknowledgment. These cover practice transfers only.",
            "Funding statement খুলে প্রিন্ট করুন বা PDF হিসেবে রাখুন। Funding activity-র Export মেনুতে Excel চাপলে একই তালিকা ডাউনলোড হয়। নিশ্চিত হওয়া কেসে আলাদা acknowledgment-ও থাকে। এতে শুধু অনুশীলনের লেনদেন থাকে।",
            new("Funding statement", "/funding/statement"), new("Funding activity", "/funding"));
        yield return new("fund-installment", "installment|installments|instalment|instalments|second payment|next payment|funding agreement|funding agreements|kisti|কিস্তি|দ্বিতীয় পেমেন্ট|কয়েক ভাগে|several parts|several payments|still not paid",
            investor
                ? "Open Agreements & installments in Funding activity and choose Propose another installment. It appears once an earlier transfer is confirmed and the agreement total is larger than what you have sent. The founder accepts each installment and it needs its own proof. This is practice only."
                : "The investor proposes each installment. It appears in Your turn for you to accept, and then needs its own deposit evidence. See what is left under Agreements & installments in Funding activity. This is practice only.",
            investor
                ? "Funding activity-র Agreements & installments অংশে Propose another installment চাপুন। আগের একটি ট্রান্সফার নিশ্চিত হলে এবং চুক্তির মোট টাকা পাঠানো টাকার চেয়ে বেশি থাকলে বাটনটি দেখা যায়। প্রতিটি কিস্তিতে প্রতিষ্ঠাতার সম্মতি ও আলাদা প্রমাণ লাগে। এটি শুধু অনুশীলন।"
                : "প্রতিটি কিস্তির প্রস্তাব দেন বিনিয়োগকারী। প্রস্তাব এলে Your turn-এ দেখে সম্মতি দিন, এরপর আলাদা জমার প্রমাণ লাগবে। কত বাকি আছে তা Funding activity-র Agreements & installments অংশে দেখুন। এটি শুধু অনুশীলন।",
            new("Agreements & installments", "/funding#agreements"), new("Your turn", "/funding?tab=action"));
        yield return new("fund-problem", "funding problem|money did not arrive|money has not arrived|money not received|deposit missing|missing deposit|dispute|withdraw proposal|withdraw my offer|cancel funding|cancel my offer|refund the investment|taka ashe nai|taka asheni|টাকা আসেনি|বিরোধ|nothing reached|did not reach|wrong amount|bhul amount|less money|ferot chai|batil korbo|does not match|money back|account e nai|denies|ar rakhbo na",
            "Open the case in Funding activity. Before a transfer, either side can cancel the terms. After that, use Report a problem and Finance will look at it. You can also dispute a confirmed transfer. Do not pay twice. Cases on hold are under Issues.",
            "Funding activity-তে কেসটি খুলুন। টাকা পাঠানোর আগে যেকোনো পক্ষ শর্ত বাতিল করতে পারেন। এরপর সমস্যা হলে Report a problem চাপুন, Finance দেখবে। নিশ্চিত হওয়া ট্রান্সফার নিয়েও আপত্তি জানানো যায়। একই টাকা দুবার পাঠাবেন না। স্থগিত কেসগুলো Issues-এ থাকে।",
            new("Funding cases", "/funding#cases"), new("Issues", "/funding?tab=hold"));
        if (a.IsFounder)
            yield return new("fund-goal", "funding goal|funding target|target amount|raise goal|লক্ষ্যমাত্রা",
                "Open Startup profile and change Profile funding goal, then save. Funding activity shows how much of it is confirmed and how much remains.",
                "Startup profile খুলে Profile funding goal-এর টাকার পরিমাণ বদলে সংরক্ষণ করুন। কতটা নিশ্চিত হয়েছে আর কত বাকি, তা Funding activity-তে দেখা যায়।",
                new("Funding goal", "/settings#funding-goal"), new("Funding activity", "/funding"));
    }

    /// <summary>The step after this one, so "what happens next?" walks through a funding case in order.</summary>
    internal static readonly IReadOnlyDictionary<string, string> FundingSteps = new Dictionary<string, string>
    {
        ["fund-home"] = "fund-offer", ["fund-offer"] = "fund-proof", ["fund-installment"] = "fund-proof", ["fund-proof"] = "fund-confirm", ["fund-confirm"] = "fund-statement"
    };
}
