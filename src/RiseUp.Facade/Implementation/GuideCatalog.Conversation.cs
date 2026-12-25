using RiseUp.Entities.Common;
using RiseUp.Facade.Common;
using RiseUp.Facade.Profiles;

namespace RiseUp.Facade.Assistance;

internal static partial class GuideCatalog
{
    private static GuideTopic Orientation(Actor actor, WorkspaceChecks checks)
    {
        const string start = "get started|where do i start|where should i start|start here|first step|new here|shuru|suru|শুরু";
        if (actor.IsFounder && checks.Identity != VerificationStatus.Verified)
            return new("start", start, "Start with founder identity. Open Verification to check the current decision and any feedback. Business checks are separate.",
                "আগে Verification খুলে প্রতিষ্ঠাতার পরিচয় যাচাইয়ের অবস্থা ও মন্তব্য দেখুন। ব্যবসার যাচাই আলাদা।",
                "Age Verification e founder identity er status ar feedback dekhun. Business verification alada.",
                new("Verification", "/verification"), new("Business verification", "/profile-evidence"));
        if (actor.IsFounder && !checks.Published)
            return new("start", start, "Complete your Startup profile, then open Publication to see what you still need before investors can find it.",
                "Startup profile পূরণ করুন। বিনিয়োগকারীদের কাছে প্রকাশের আগে কী বাকি আছে তা Publication থেকে দেখুন।",
                "Startup profile puron korun. Investor ra dekhte pawar age ki baki ache Publication e dekhun.",
                new("Startup profile", "/settings#startup-editor"), new("Publication", "/settings#publication"));
        if (actor.IsFounder)
            return new("start", start, "Your startup page is published. Explore recommended investors, then prepare your pitch in Pitch Studio.",
                "আপনার স্টার্টআপ পেজ প্রকাশিত হয়েছে। Recommended থেকে বিনিয়োগকারী খুঁজুন, তারপর Pitch Studio-তে পিচ তৈরি করুন।",
                "Apnar startup page published. Recommended theke investor khujun, tarpor Pitch Studio te pitch toiri korun.",
                new("Recommended investors", "/discover"), new("Pitch Studio", "/pitches"));
        if (actor.IsInvestor && (checks.Identity != VerificationStatus.Verified || !checks.AffiliationVerified))
            return new("start", start, "To receive pitches, check your identity and affiliation first. You can browse startups while you wait.",
                "পিচ পেতে আগে পরিচয় ও প্রতিষ্ঠানের যাচাই দেখুন। অপেক্ষার সময় স্টার্টআপ দেখতে পারেন।",
                "Pitch pete age identity ar affiliation check korun. Opekkhar shomoy startup dekhte paren.",
                new("Verification", "/verification"), new("Affiliation", "/profile-evidence"), new("Browse startups", "/startups"));
        if (actor.IsInvestor)
            return new("start", start, "Explore recommended startups and shortlist the ones you want to revisit. Check Pitch preferences to manage incoming pitches.",
                "Recommended থেকে স্টার্টআপ দেখে পছন্দগুলো Shortlist-এ রাখুন। পিচ পাওয়ার নিয়ম Pitch preferences-এ দেখুন।",
                "Recommended theke startup dekhe pochonder gulo Shortlist e rakhun. Pitch preferences e receiving settings dekhun.",
                new("Recommended startups", "/discover"), new("Pitch preferences", "/settings#investment-preferences"));
        if (actor.IsTeamMember)
            return new("start", start, "Complete your profile and open Messages to find the conversations assigned to you.",
                "প্রোফাইল পূরণ করুন। আপনার জন্য নির্ধারিত কথোপকথন Messages-এ পাবেন।",
                "Profile puron korun. Apnar assigned conversation Messages e paben.",
                new("Edit profile", "/me/edit"), new("Messages", "/conversations"));
        return new("start", start, "Explore startups and investors to see who’s building and funding new businesses.",
            "কারা নতুন উদ্যোগ নিচ্ছেন আর কারা বিনিয়োগ করছেন জানতে প্রোফাইলগুলো দেখুন।",
            "Kara startup toiri korchhen ar kara invest korchhen dekhte profile gulo dekhun.",
            new("Browse startups", "/startups"), new("Browse investors", "/investors"));
    }

    internal static GuideTopic PitchHelp(GuideTopic topic, WorkspaceChecks checks)
    {
        if (checks.Identity != VerificationStatus.Verified)
            return topic with
            {
                English = "Check Verification first. Your identity needs a current approval before you can use pitching. Look for the review decision and any requested changes.",
                Bangla = "আগে Verification দেখুন। পিচের জন্য পরিচয় যাচাইয়ের অনুমোদন প্রয়োজন। সিদ্ধান্ত ও সংশোধনের অনুরোধ থাকলে সেখানে দেখবেন।",
                Banglish = "Age Verification dekhun. Pitch er jonno identity approval lagbe. Review decision ar kono correction chaile sekhane dekhte parben.",
                Links = [new("Verification", "/verification")]
            };
        if (topic.Id == "pitch" && !checks.Published)
            return topic with
            {
                English = "Your startup page is still unpublished. Check the Publication requirements and publish your page before sending a pitch. You can keep working on a draft.",
                Bangla = "আপনার স্টার্টআপ পেজ এখনও প্রকাশিত হয়নি। Publication-এর শর্ত পূরণ করে পেজ প্রকাশ করুন। তার আগে পিচের খসড়া রাখতে পারেন।",
                Banglish = "Apnar startup page ekhono publish hoyni. Publication er requirements dekhe page publish korun. Tar age pitch draft kore rakhte parben.",
                Links = [new("Publication", "/settings#publication"), new("Pitch Studio", "/pitches")]
            };
        if (topic.Id == "pitch")
            return topic with
            {
                English = "Check your wallet for a credit and Sent pitches for a pending request. The investor must be verified and accepting pitches. Which message do you see when you try to send?",
                Bangla = "Wallet-এ ক্রেডিট ও Sent pitches-এ আগের অনুরোধ অপেক্ষমাণ আছে কি না দেখুন। বিনিয়োগকারীকে যাচাইকৃত হতে হবে এবং পিচ গ্রহণ চালু রাখতে হবে। পাঠালে কী বার্তা দেখাচ্ছে?",
                Banglish = "Wallet e credit ar Sent pitches e pending request ache kina dekhun. Investor verified hote hobe ar pitch receiving on thakte hobe. Pathate gele ki message dekhachhe?",
                Links = [new("Wallet", "/wallet"), new("Sent pitches", "/pitches?tab=sent"), new("Pitch Studio", "/pitches")]
            };
        if (!checks.AffiliationVerified)
            return topic with
            {
                English = "Your affiliation still needs approval. Open Affiliation to review your organization and role. Receiving pitches pauses while new evidence is under review.",
                Bangla = "প্রতিষ্ঠানের সঙ্গে আপনার সম্পর্কের অনুমোদন প্রয়োজন। Affiliation-এ প্রতিষ্ঠান ও পদবি দেখুন। নতুন প্রমাণ যাচাই চলাকালে পিচ গ্রহণ বন্ধ থাকে।",
                Banglish = "Apnar affiliation approval ekhono lagbe. Affiliation e organization ar role dekhun. Notun proof review cholakalin pitch receiving bondho thake.",
                Links = [new("Affiliation", "/profile-evidence")]
            };
        if (!checks.IntakeConfigured)
            return topic with
            {
                English = "Complete Pitch preferences. Check investor type, industries, startup stages and the no-fee pledge. Then switch on Receive pitches.",
                Bangla = "Pitch preferences-এ বিনিয়োগকারীর ধরন, খাত, স্টার্টআপের পর্যায় ও ফি না নেওয়ার অঙ্গীকার দেখুন। তারপর Receive pitches চালু করুন।",
                Banglish = "Pitch preferences e investor type, industry, stage ar no-fee pledge check korun. Tarpor Receive pitches on korun."
            };
        return checks.Receiving
            ? topic with
            {
                English = "Receive pitches is already on. Open Pitches to review incoming requests or adjust your preferences.",
                Bangla = "Receive pitches চালু আছে। নতুন অনুরোধ দেখতে Pitches খুলুন অথবা পছন্দ পরিবর্তন করুন।",
                Banglish = "Receive pitches already on ache. Notun request dekhte Pitches khulun ba preferences change korun.",
                Links = [new("Pitches", "/requests"), new("Pitch preferences", "/settings#investment-preferences")]
            }
            : topic with
            {
                English = "Your preferences are complete, but receiving is off. Open Receive pitches in Settings and switch it on.",
                Bangla = "আপনার পছন্দগুলো পূরণ করা আছে। Settings থেকে Receive pitches চালু করুন।",
                Banglish = "Preferences complete ache. Settings theke Receive pitches on korun.",
                Links = [new("Receive pitches", "/settings#pitch-intake")]
            };
    }

    internal static GuideTopic Overview(GuideTopic start) => start with
    {
        Id = "overview",
        English = "RiseUp connects startup founders and investors in Bangladesh. Founders share progress and send pitches. Investors discover startups, review pitches and start conversations.\n\n" + start.English,
        Bangla = "RiseUp বাংলাদেশের স্টার্টআপ প্রতিষ্ঠাতা ও বিনিয়োগকারীদের যোগাযোগের একটি প্ল্যাটফর্ম। প্রতিষ্ঠাতারা কাজের অগ্রগতি জানান ও পিচ পাঠান। বিনিয়োগকারীরা স্টার্টআপ খুঁজে পিচ দেখেন এবং আলোচনা শুরু করতে পারেন।\n\n" + start.Bangla,
        Banglish = "RiseUp holo Bangladesh er startup founder ar investor der jogajoger platform. Founder ra update share koren ar pitch pathan. Investor ra startup khuje pitch dekhen ar alochona shuru korte paren.\n\n" + start.Banglish
    };

    internal static GuideTopic Next(GuideTopic topic, GuideTopic start) => topic.Id switch
    {
        "overview" => start,
        "team" => topic with
        {
            English = "After creating the account, share the sign-in details privately. The member must sign in and approve their public listing. For a co-founder, identity verification is also required.",
            Bangla = "অ্যাকাউন্ট তৈরির পর লগইন তথ্য ব্যক্তিগতভাবে দিন। সদস্যকে লগইন করে প্রকাশের সম্মতি দিতে হবে। সহপ্রতিষ্ঠাতার পরিচয় যাচাইও লাগবে।",
            Banglish = "Account toiri hole login details privately din. Member ke sign in kore public listing approve korte hobe. Co-founder hole identity verification o lagbe."
        },
        "business" or "trade" or "rjsc" => topic with
        {
            English = "Check each row under Required checks. If it says In review, wait for a decision. If it says Proof needed, open Add proof and attach only the requested file.",
            Bangla = "Required checks-এর প্রতিটি সারি দেখুন। In review হলে সিদ্ধান্তের জন্য অপেক্ষা করুন। Proof needed হলে Add proof খুলে শুধু চাওয়া ফাইলটি দিন।",
            Banglish = "Required checks e protita status dekhun. In review hole decision er jonno opekkha korun. Proof needed hole Add proof e shudhu chawa file ta din."
        },
        "pitch" => topic with
        {
            English = "Review the recipient, package and note before sending. After delivery, check Sent pitches for the investor’s response.",
            Bangla = "পাঠানোর আগে প্রাপক, প্যাকেজ ও নোট মিলিয়ে নিন। পিচ পৌঁছালে Sent pitches-এ উত্তর দেখুন।",
            Banglish = "Pathanor age recipient, package ar note miliye nin. Delivery hole Sent pitches e response dekhun.",
            Links = [new("Send a pitch", "/pitches?tab=send"), new("Sent pitches", "/pitches?tab=sent")]
        },
        _ => topic
    };
}
