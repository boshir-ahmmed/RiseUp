using RiseUp.Entities.Common;
using RiseUp.Facade.Common;
using RiseUp.Facade.Profiles;

namespace RiseUp.Facade.Assistance;

// Build the permitted set before retrieval. Never accept a URL from the client or a model.
internal sealed record GuideTopic(string Id, string Keywords, string English, string Bangla, string Banglish, params GuideLink[] Links)
{
    internal string In(string language) => language switch { "bn" => Bangla, "bn-Latn" => Banglish, _ => English };
}

internal static partial class GuideCatalog
{
    internal static IEnumerable<GuideTopic> For(Actor a, WorkspaceChecks checks)
    {
        yield return Orientation(a, checks);
        if (a.IsFounder)
        {
            yield return new("trade", "trade licence|trade license|ট্রেড লাইসেন্স|tred license",
                "Open Trade licence under Required checks. Enter the licence number, issuer, registered name, holder, activity, address, issue date and expiry. Attach proof only if requested.",
                "Required checks থেকে Trade licence খুলুন। লাইসেন্স নম্বর, ইস্যুকারী কর্তৃপক্ষ, নিবন্ধিত নাম, লাইসেন্সধারী, ব্যবসার ধরন, ঠিকানা, ইস্যু ও মেয়াদ শেষের তারিখ দিন। প্রমাণ চাইলে তবেই ফাইল দিন।",
                "Required checks theke Trade licence khulun. Licence number, issuer, registered name, holder, business activity, address, issue ar expiry date din. Proof chaile tokhon file din.",
                new GuideLink("Business verification", "/profile-evidence"));
            yield return new("rjsc", "rjsc|incorporation|আরজেএসসি",
                "If RJSC registration is on your checklist, open its form. Use the registration number, registered name, company type, incorporation date and address from your record. Upload proof only if requested.",
                "তালিকায় RJSC registration থাকলে ফর্মটি খুলুন। নিবন্ধন নম্বর, নিবন্ধিত নাম, কোম্পানির ধরন, নিবন্ধনের তারিখ ও ঠিকানা দিন। প্রমাণ চাইলে তবেই ফাইল দিন।",
                "Checklist e RJSC registration thakle form ta khulun. Registration number, registered name, company type, incorporation date ar address din. Proof chaile tokhon file din.",
                new GuideLink("Business verification", "/profile-evidence"));
            yield return new("business", "business verification|business|company registration|tax|vat|tin|ব্যবসা|কোম্পানি|ব্যবসার|ব্যবসায়িক|bebsha|byabsha",
                "Save your legal structure in Startup profile. In Business verification, open each required form. Attach proof only if a reviewer asks.",
                "Startup profile-এ ব্যবসার আইনি ধরন সংরক্ষণ করুন। Business verification-এ প্রয়োজনীয় ফর্মগুলো পূরণ করুন। পর্যালোচক চাইলে তবেই প্রমাণপত্র দিন।",
                "Startup profile e legal structure save korun. Business verification e required form gulo puron korun. Reviewer chaile proof din.",
                new("Business verification", "/profile-evidence"), new("Startup profile", "/settings#startup-editor"));
            yield return new("funding", "funding|fundraising|raise capital|raise money|find funding|investment chai|fund lagbe|ফান্ডিং|তহবিল|বিনিয়োগ চাই",
                "Start by publishing a clear Startup profile. In Recommended, look for investors who match your industry and stage. Prepare your materials in Pitch Studio and send an individual note. Sending a pitch does not guarantee funding.",
                "আগে Startup profile পূরণ করে প্রকাশ করুন। Recommended থেকে আপনার খাত ও পর্যায়ের সঙ্গে মানানসই বিনিয়োগকারী খুঁজুন। Pitch Studio-তে উপকরণ তৈরি করে আলাদা নোট পাঠান। পিচ পাঠালেই বিনিয়োগ নিশ্চিত হয় না।",
                "Age Startup profile puron kore publish korun. Recommended e apnar industry ar stage er sathe mile emon investor khujun. Pitch Studio te materials ready kore alada note pathan. Pitch pathalei funding guaranteed na.",
                new("Startup profile", "/settings#startup-editor"), new("Recommended investors", "/discover"), new("Pitch Studio", "/pitches"));
            yield return new("pitch", "send a pitch|pitch studio|pitch|pitches|পিচ|পিচ পাঠাতে|পিচিং|pich|pitch pathabo",
                "Open Pitch Studio, check the package, then choose Send a pitch. Select an investor and write your own note. One credit is charged only on delivery.",
                "Pitch Studio-তে প্যাকেজ দেখে Send a pitch খুলুন। বিনিয়োগকারী বেছে নিজের নোট লিখুন। পিচ পৌঁছালে এক ক্রেডিট কাটবে।",
                "Pitch Studio te package check kore Send a pitch khulun. Investor beche nijer note likhun. Deliver hole ek credit katbe.",
                new("Pitch Studio", "/pitches"), new("Pitch checklist", "/pitches?tab=guide"), new("Send a pitch", "/pitches?tab=send"));
            yield return new("credits", "wallet|balance|payment|orders|credits|credit|tokens|টোকেন|ওয়ালেট|ক্রেডিট|পেমেন্ট|টাকা|taka",
                "Wallet shows your credit balance and lets you buy more. If you paid but the credits are missing, check that order’s status in Payment orders. Credit history lists every charge. Sending a pitch costs 1 credit.",
                "Wallet-এ ক্রেডিটের ব্যালেন্স দেখুন ও নতুন ক্রেডিট কিনুন। টাকা দেওয়ার পরও ক্রেডিট না এলে Payment orders-এ অর্ডারের অবস্থা দেখুন। খরচের তালিকা Credit history-তে আছে। একটি পিচ পাঠাতে ১ ক্রেডিট লাগে।",
                "Wallet e credit balance dekhun ar notun credit kinun. Taka deyar poreo credit na ashle Payment orders e order er status dekhun. Khorocher list Credit history te ache. Ekta pitch pathate 1 credit lage.",
                new("Wallet", "/wallet"), new("Payment orders", "/wallet#orders"), new("Credit history", "/wallet#history"));
            yield return new("startup", "startup profile|publish|publication|traction|প্রকাশ|স্টার্টআপ প্রোফাইল|startup page",
                checks.Published ? "Your startup page is published. Edit company details in Startup profile." : "Complete Startup profile, then review the publication requirements.",
                checks.Published ? "আপনার স্টার্টআপ প্রকাশিত হয়েছে। Startup profile-এ তথ্য বদলান।" : "Startup profile পূরণ করে প্রকাশের শর্তগুলো দেখুন।",
                checks.Published ? "Apnar startup published. Startup profile e information edit korun." : "Startup profile puron kore publish korar requirements dekhun.",
                new("Startup profile", "/settings#startup-editor"), new("Publication", "/settings#publication"));
            yield return new("team", "team|team member|add member|invite member|member add|teammate|employee|cofounder|co founder|group access|টিম|সদস্য|সহপ্রতিষ্ঠাতা",
                "You can add up to five people to your startup. In Add team member, enter their name, designation, username and email. Choose the groups they can read, then select Create account.",
                "আপনার স্টার্টআপে পাঁচজন পর্যন্ত সদস্য যোগ করতে পারেন। Add team member ফর্মে নাম, পদবি, ইউজারনেম ও ইমেইল দিন। কোন গ্রুপগুলো দেখতে পারবেন তা বেছে Create account চাপুন।",
                "Apnar startup e 5 jon porjonto member add korte parben. Add team member form e naam, designation, username ar email din. Kon group dekhte parbe beche Create account chapun.",
                new("Add team member", "/team#member-form"), new("Manage team", "/team"));
            yield return new("phone", "phone|mobile|ফোন|মোবাইল",
                "Open phone verification to review or change your number.", "ফোন নম্বর যাচাই বা বদলাতে Phone verification খুলুন।",
                "Number verify ba change korte Phone verification khulun.", new GuideLink("Phone verification", "/me/phone"));
        }
        if (a.IsInvestor)
        {
            yield return new("affiliation", "affiliation|organization|organisation|firm|প্রতিষ্ঠান|প্রতিষ্ঠানের",
                "Open Affiliation to submit your organization and role for review.", "প্রতিষ্ঠান ও পদবির তথ্য জমা দিতে Affiliation খুলুন।",
                "Organization ar role review korte Affiliation e information din.", new GuideLink("Affiliation", "/profile-evidence"));
            yield return new("intake", "pitch preferences|intake|receive pitches|receiving|preferences|পিচ গ্রহণ|পছন্দ",
                "Check your identity and affiliation, then review which pitches you receive in Pitch preferences.",
                "পরিচয় ও প্রতিষ্ঠানের যাচাই দেখে Pitch preferences-এ পিচ গ্রহণের সেটিংস দেখুন।",
                "Identity ar affiliation check kore Pitch preferences e receiving settings dekhun.",
                new("Pitch preferences", "/settings#investment-preferences"), new("Verification", "/verification"));
            yield return new("shortlist", "shortlist|shortlisted|শর্টলিস্ট",
                "Use Shortlist to revisit startups you marked for later.", "পছন্দের স্টার্টআপগুলো Shortlist-এ দেখুন।",
                "Pochonder startup gulo Shortlist e dekhun.", new GuideLink("Shortlist", "/shortlist"));
        }
        if (a.IsFounder || a.IsInvestor)
        {
            yield return new("identity", "verification|verify|verified|identity|nid|rejected|যাচাই|ভেরিফাই|ভেরিফিকেশন|পরিচয়|ভেরিফিকেশন স্ট্যাটাস",
                a.IsFounder ? "A reviewer checks your identity so investors know a real person is behind the startup. You need this approval before you can send a pitch. Open Verification to see your status, any feedback and the next step."
                    : "A reviewer checks your identity so founders know a real investor is behind the profile. You need this approval before you can receive pitches. Open Verification to see your status, any feedback and the next step.",
                a.IsFounder ? "স্টার্টআপের পেছনে একজন আসল মানুষ আছেন, বিনিয়োগকারীরা যেন তা জানতে পারেন, তাই একজন পর্যালোচক আপনার পরিচয় যাচাই করেন। পিচ পাঠানোর আগে এই অনুমোদন লাগে। অবস্থা, মতামত ও পরের ধাপ দেখতে Verification খুলুন।"
                    : "প্রোফাইলের পেছনে একজন আসল বিনিয়োগকারী আছেন, প্রতিষ্ঠাতারা যেন তা জানতে পারেন, তাই একজন পর্যালোচক আপনার পরিচয় যাচাই করেন। পিচ পাওয়ার আগে এই অনুমোদন লাগে। অবস্থা, মতামত ও পরের ধাপ দেখতে Verification খুলুন।",
                a.IsFounder ? "Startup er pichone ekjon real manush achen, investor ra jeno ta jante pare, tai ekjon reviewer apnar identity check koren. Pitch pathanor age ei approval lagbe. Status, feedback ar porer step dekhte Verification khulun."
                    : "Profile er pichone ekjon real investor achen, founder ra jeno ta jante pare, tai ekjon reviewer apnar identity check koren. Pitch pawar age ei approval lagbe. Status, feedback ar porer step dekhte Verification khulun.",
                new("Verification", "/verification"), new(a.IsFounder ? "Business verification" : "Affiliation", "/profile-evidence"));
            yield return new("requests", a.IsFounder ? "requests|request|invitations|invitation|আমন্ত্রণ" : "requests|pitches|pitch|invitation|invitations|পিচ|আমন্ত্রণ",
                "Open your requests to review incoming items and check their status before responding.",
                "উত্তর দেওয়ার আগে অনুরোধের তালিকা খুলে অবস্থা দেখুন।", "Reply deyar age request list e status dekhun.",
                new GuideLink(a.IsFounder ? "Requests" : "Pitches", "/requests"));
            yield return new("matches", "recommendations|recommended|discover|match|matches|matching|connected|connections|কানেকশন|সুপারিশ|ম্যাচ",
                "Use Recommended to find profile matches and Connected to revisit existing connections.",
                "প্রস্তাবিত প্রোফাইলের জন্য Recommended ও আগের সংযোগের জন্য Connected খুলুন।",
                "Profile match pete Recommended ar ager connection dekhte Connected khulun.",
                new("Recommended", "/discover"), new("Connected", "/discover/connected"));
            yield return new("posts", "new post|post|posts|reel|reels|পোস্ট|রিল",
                "Use My posts to create an update or review a draft.", "নতুন পোস্ট বা খসড়ার জন্য My posts খুলুন।",
                "Notun post ba draft dekhte My posts khulun.", new("New post", "/my-posts#compose-heading"), new("My posts", "/my-posts"));
            yield return new("library", "library|files|file|documents|ফাইল|ডকুমেন্ট|লাইব্রেরি",
                "Open your file library to see documents available to you.", "আপনার জন্য উপলব্ধ ফাইলগুলো লাইব্রেরিতে দেখুন।",
                "Apnar available file gulo library te dekhun.", new GuideLink(a.IsFounder ? "Library" : "Shared files", "/library"));
            yield return new("dashboard", "dashboard|analytics|ড্যাশবোর্ড",
                a.IsFounder ? "Dashboard shows your activity, including how many times your profile was viewed." : "Open Dashboard for your activity overview.",
                a.IsFounder ? "Dashboard-এ আপনার কাজের সারাংশ এবং প্রোফাইল কতবার দেখা হয়েছে তা পাবেন।" : "কাজের সারাংশ দেখতে Dashboard খুলুন।",
                a.IsFounder ? "Dashboard e apnar activity ar profile kotobar dekha hoyeche ta paben." : "Activity dekhte Dashboard khulun.", new GuideLink("Dashboard", "/dashboard"));
        }
        if (a.IsFounder || a.IsInvestor || a.IsTeamMember)
            yield return new("messages", "messages|message|inbox|conversation|chat|meeting|মেসেজ|বার্তা|মিটিং",
                "Open Messages and select a conversation. To arrange a meeting, use Meetings inside it and offer up to 3 times. The call itself happens on your own video app.",
                "Messages-এ একটি কথোপকথন খুলুন। মিটিং ঠিক করতে ভেতরের Meetings থেকে সর্বোচ্চ ৩টি সময় প্রস্তাব করুন। কল হবে আপনার নিজের ভিডিও অ্যাপে।",
                "Messages e conversation khulun. Meeting thik korte bhitorer Meetings theke 3 ta porjonto shomoy propose korun. Call hobe apnar nijer video app e.", new GuideLink("Messages", "/conversations"));
        if (a.IsTeamMember)
            yield return new("team-check", "verify|verification|identity|পরিচয়|যাচাই",
                "Open Verification to review your team identity checks.", "দলের পরিচয় যাচাই করতে Verification খুলুন।",
                "Team identity verify korte Verification khulun.", new GuideLink("Verification", "/profile-evidence"));
        if (a.IsAdmin(AdminRole.VerificationAdmin) || a.IsAdmin(AdminRole.SuperAdmin))
            yield return new("review", "review|verify|verification|business|যাচাই|ব্যবসা",
                "Use the business queue for company checks and the identity queue for personal verification.",
                "ব্যবসার জন্য Business checks আর পরিচয়ের জন্য Identity queue খুলুন।",
                "Business er jonno Business checks ar identity er jonno Identity queue khulun.",
                new("Business checks", "/profile-evidence#companies"), new("Identity queue", "/admin/verification"));
        if (a.IsAuthenticated)
        {
            yield return new("profile", "profile|photo|picture|প্রোফাইল|ছবি",
                "Open Edit profile to update your details or photo.", "তথ্য বা ছবি বদলাতে Edit profile খুলুন।",
                "Details ba photo change korte Edit profile khulun.", new("Edit profile", "/me/edit"), new("View profile", "/me"));
            yield return new("alerts", "notifications|notification|alerts|নোটিফিকেশন",
                "Open Alerts to review notifications.", "নোটিফিকেশন দেখতে Alerts খুলুন।",
                "Notification dekhte Alerts khulun.", new GuideLink("Alerts", "/notifications"));
        }
        else
            yield return new("join", "login|sign in|join|register|account|নিবন্ধন|অ্যাকাউন্ট|লগইন",
                "Sign in or create an account to access your workspace.", "নিজের কাজের পাতা খুলতে লগইন করুন বা অ্যাকাউন্ট খুলুন।",
                "Workspace e jete sign in korun ba account khulun.", new("Sign in", "/login"), new("Create account", "/register"));

        yield return new("investors", "investors|investor|বিনিয়োগকারী|ইনভেস্টর|বিনিয়োগকারী",
            "Open Investors and narrow the list by location. Read a profile to see whether their interests fit your startup before reaching out.",
            "Investors খুলে এলাকা বেছে নিন। যোগাযোগের আগে প্রোফাইল দেখে নিন কোন ধরনের স্টার্টআপে তাঁরা আগ্রহী।",
            "Investors e location diye filter korun. Jogajog korar age profile dekhe nin kon dhoroner startup e tara interested.", new GuideLink("Browse investors", "/investors"));
        yield return new("startups", "startup|startups|স্টার্টআপ",
            "Open Startups and filter the directory.", "Startups খুলে ফিল্টার দিয়ে খুঁজুন।",
            "Startups e filter diye khujun.", new GuideLink("Browse startups", "/startups"));
        foreach (var topic in Policies(a)) yield return topic;
        yield return new("tools", "tools|help|support|guide|সাহায্য|সহায়তা",
            "What are you trying to do? Tell me which page you’re on and where you got stuck. I can guide you through the next step.",
            "কী করতে চাইছেন? কোন পাতায় কোথায় আটকে গেছেন বললে পরের ধাপ দেখাতে পারি।",
            "Ki korte chachhen? Kon page e kothay atke gechen bolle porer step dekhate parbo.", new("All tools", "/tools"), new("Help", "/faq"));
    }
}
