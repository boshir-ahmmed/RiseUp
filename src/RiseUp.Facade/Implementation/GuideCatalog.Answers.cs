using RiseUp.Facade.Common;

namespace RiseUp.Facade.Assistance;

internal static partial class GuideCatalog
{
    // Rules quoted here come from How it works, Pricing, FAQ and BusinessRules. Update both together.
    private static IEnumerable<GuideTopic> Policies(Actor a)
    {
        var member = a.IsFounder || a.IsInvestor;
        if (a.IsFounder)
        {
            yield return new("pitch-deck", "pitch deck|deck|slides|slide|presentation|pitch video|ডেক|স্লাইড|পিচ ভিডিও",
                "In Pitch Studio, open Deck and choose Upload PDF deck. The file can be up to 20 MB. You can also type short slides there, and add a pitch video under Videos.",
                "Pitch Studio-তে Deck খুলে Upload PDF deck চাপুন। ফাইল সর্বোচ্চ ২০ MB হতে পারে। সেখানে স্লাইড লিখেও দিতে পারেন। পিচ ভিডিও যোগ করতে Videos খুলুন।",
                "Pitch Studio te Deck khule Upload PDF deck chapun. File 20 MB porjonto hote pare. Sekhane slide likheo dite paren. Pitch video add korte Videos khulun.",
                new GuideLink("Pitch Studio", "/pitches"));
            yield return new("pitch-reply", "reply to my pitch|pitch declined|declined|credit back|refund|no reply|ferot|ফেরত|উত্তর দেয়নি",
                "An investor has 14 days to answer a pitch. If it expires, you can send a new one straight away. If it is declined, you can send again 14 days after the original date. The credit for a delivered pitch is not refunded.",
                "পিচের উত্তর দিতে বিনিয়োগকারী ১৪ দিন সময় পান। মেয়াদ শেষ হলে সঙ্গে সঙ্গে নতুন পিচ পাঠাতে পারবেন। প্রত্যাখ্যান করলে প্রথম পাঠানোর ১৪ দিন পর আবার পাঠানো যাবে। পৌঁছে যাওয়া পিচের ক্রেডিট ফেরত দেওয়া হয় না।",
                "Pitch er uttor dite investor 14 din shomoy pan. Meyad shesh hole shathe shathe notun pitch pathate parben. Decline korle prothom pathanor 14 din por abar pathano jabe. Deliver howa pitch er credit ferot deya hoy na.",
                new("Sent pitches", "/pitches?tab=sent"), new("Credit history", "/wallet#history"));
        }
        if (a.IsInvestor)
            yield return new("invite", "invite a startup|invite to connect|send an invitation|contact a founder|আমন্ত্রণ পাঠাতে",
                "Open a startup’s page and choose Invite to connect. Invitations are free, and you can send up to 10 each day. A private chat opens when the founder accepts.",
                "স্টার্টআপের পেজ খুলে Invite to connect চাপুন। আমন্ত্রণ পাঠাতে টাকা লাগে না, দিনে সর্বোচ্চ ১০টি পাঠাতে পারবেন। প্রতিষ্ঠাতা রাজি হলে ব্যক্তিগত চ্যাট খুলবে।",
                "Startup er page khule Invite to connect chapun. Invitation free, dine 10 ta porjonto pathate parben. Founder accept korle private chat khulbe.",
                new GuideLink("Browse startups", "/startups"));
        if (member)
        {
            yield return new("posts-review", "post rejected|post was rejected|needs revision|safety check|not approved|post reject|pitch reject|পোস্ট বাতিল|পিচ বাতিল|বাতিল হলো",
                "Every post and pitch note goes through an automatic safety check. If it was not approved, edit the text and submit it again. Unsafe content and promises such as guaranteed profit or no risk are rejected. If the check was unavailable, your draft is saved and you can try again. A pitch that is not delivered costs no credit.",
                "প্রতিটি পোস্ট ও পিচের নোট স্বয়ংক্রিয় নিরাপত্তা যাচাইয়ের মধ্য দিয়ে যায়। অনুমোদন না পেলে লেখা ঠিক করে আবার জমা দিন। ক্ষতিকর লেখা এবং নিশ্চিত লাভ বা ঝুঁকি নেই এমন প্রতিশ্রুতি বাতিল হয়। যাচাই সাময়িক বন্ধ থাকলে খসড়া জমা থাকে, পরে আবার চেষ্টা করুন। পিচ না পৌঁছালে ক্রেডিট কাটে না।",
                "Protita post ar pitch note automatic safety check er moddhe diye jay. Approve na hole lekha thik kore abar submit korun. Khotikor lekha ar guaranteed profit ba no risk er moto promise reject hoy. Check bondho thakle draft save thake, pore abar try korun. Pitch deliver na hole credit kate na.",
                a.IsFounder ? [new("My posts", "/my-posts"), new("Pitch Studio", "/pitches"), new("Community guidelines", "/legal/guidelines")]
                    : [new("My posts", "/my-posts"), new("Community guidelines", "/legal/guidelines")]);
            yield return new("block", "block|mute|report|spam|abuse|harass|harassing|bothering me|birokto|ব্লক|রিপোর্ট|বিরক্ত",
                "In Messages, open the conversation, then Profile, contact and chat controls. Choose Mute to silence it, or Block to pause messaging for both of you. Use Report beside a message, or on a startup page or post, to tell the moderators.",
                "Messages-এ কথোপকথনটি খুলে Profile, contact and chat controls চাপুন। শব্দ বন্ধ রাখতে Mute আর দুজনের বার্তা আদান-প্রদান থামাতে Block বেছে নিন। মডারেটরকে জানাতে বার্তার পাশে, স্টার্টআপ পেজে বা পোস্টে Report ব্যবহার করুন।",
                "Messages e conversation ta khule Profile, contact and chat controls chapun. Chup rakhte Mute, ar dujoner message bondho korte Block bachun. Moderator ke janate message er pashe, startup page e ba post e Report use korun.",
                new("Messages", "/conversations"), new("Community guidelines", "/legal/guidelines"));
            yield return new("investment", "investment record|record an investment|confirm investment|investment money|transfer money|bank transfer|send money|বিনিয়োগের টাকা|invest er taka",
                "RiseUp does not hold or move investment money. You and the other side agree and transfer outside RiseUp. Afterwards, open your conversation in Messages, choose Investment record and enter the amount. It counts once both sides confirm.",
                "RiseUp বিনিয়োগের টাকা রাখে না বা পাঠায় না। চুক্তি ও লেনদেন দুই পক্ষ RiseUp-এর বাইরে করেন। এরপর Messages-এ কথোপকথন খুলে Investment record-এ টাকার পরিমাণ লিখুন। দুই পক্ষ নিশ্চিত করলে তা গণ্য হবে।",
                "RiseUp investment er taka rakhe na ba pathay na. Agreement ar transfer dui pokkho RiseUp er baire koren. Tarpor Messages e conversation khule Investment record e amount likhun. Dui pokkho confirm korle count hobe.",
                new GuideLink("Messages", "/conversations"));
            yield return new("close-account", "delete my account|delete account|close my account|close account|অ্যাকাউন্ট মুছে|account delete",
                "Open Settings and go to Delete account at the bottom of the page. Read what is removed before you confirm.",
                "Settings খুলে পাতার নিচে Delete account দেখুন। নিশ্চিত করার আগে কী কী মুছে যাবে পড়ে নিন।",
                "Settings khule page er niche Delete account dekhun. Confirm korar age ki ki muche jabe pore nin.",
                new GuideLink("Settings", "/settings#security"));
        }
        if (!a.IsTeamMember)
            yield return a.IsAuthenticated
                ? new("password", "change password|change my password|forgot password|forgot my password|reset password|password|পাসওয়ার্ড",
                    "Open Change password to set a new one. If you don’t remember the current one, sign out and choose Forgot password? on the sign-in page. The emailed link works for 60 minutes.",
                    "নতুন পাসওয়ার্ড দিতে Change password খুলুন। বর্তমান পাসওয়ার্ড মনে না থাকলে লগআউট করে লগইন পাতায় Forgot password? চাপুন। ইমেইলের লিংক ৬০ মিনিট কাজ করে।",
                    "Notun password dite Change password khulun. Ekhonkar password mone na thakle sign out kore login page e Forgot password? chapun. Email er link 60 minute kaj kore.",
                    new GuideLink("Change password", "/account/change-password"))
                : new("password", "forgot password|forgot my password|reset password|password|পাসওয়ার্ড",
                    "Open Reset password and enter your email. The link we send works once, for 60 minutes. After 5 wrong attempts, sign-in is locked for 15 minutes.",
                    "Reset password খুলে আপনার ইমেইল দিন। পাঠানো লিংক একবার, ৬০ মিনিটের মধ্যে কাজ করবে। ৫ বার ভুল হলে ১৫ মিনিট লগইন বন্ধ থাকে।",
                    "Reset password khule apnar email din. Link ta ekbar, 60 minute er moddhe kaj korbe. 5 bar vul hole 15 minute login bondho thake.",
                    new GuideLink("Reset password", "/account/forgot-password"));
        else
            yield return new("password", "password|পাসওয়ার্ড",
                "Team passwords are managed by the startup owner. Ask them to reset yours from Manage team.",
                "দলের সদস্যদের পাসওয়ার্ড স্টার্টআপের মালিক দেন। Manage team থেকে নতুন পাসওয়ার্ড দিতে তাঁকে বলুন।",
                "Team member der password startup owner den. Manage team theke notun password dite take bolun.");
        yield return new("appearance", "dark mode|light mode|night mode|dark theme|light theme|theme|appearance|colour|color|ডার্ক মোড|লাইট মোড|থিম",
            "Open your account menu in the header or sidebar and switch Dark mode on or off. This browser remembers your choice.",
            "হেডার বা সাইডবারে আপনার অ্যাকাউন্ট মেনু খুলে Dark mode চালু বা বন্ধ করুন। এই ব্রাউজার আপনার পছন্দ মনে রাখবে।",
            "Header ba sidebar e apnar account menu khule Dark mode on ba off korun. Ei browser apnar choice mone rakhbe.");
        yield return new("privacy", "privacy|private chats|who can read|who can see|গোপনীয়তা|কে দেখতে",
            "Only the people in a conversation can read it. A moderator can open a specific message only after it is reported, and that access is logged. Email and phone details stay hidden until a pitch or invitation is accepted.",
            "কথোপকথন শুধু অংশগ্রহণকারীরাই পড়তে পারেন। কোনো বার্তা রিপোর্ট হলে মডারেটর শুধু সেটি দেখতে পারেন এবং তার রেকর্ড থাকে। পিচ বা আমন্ত্রণ গ্রহণের আগে ইমেইল ও ফোন নম্বর গোপন থাকে।",
            "Conversation shudhu participant ra porte pare. Kono message report hole moderator shudhu sheta dekhte pare, ar tar record thake. Pitch ba invitation accept howar age email ar phone number hidden thake.",
            new GuideLink("Privacy policy", "/legal/privacy"));
        yield return new("badge", "badge|verified badge|why are startups checked|ব্যাজ",
            "Verification shows that a person at RiseUp reviewed the member’s identity and business or credential documents. It helps you avoid fake profiles. It does not judge performance or risk, so it is not a sign that an investment is safe.",
            "যাচাই মানে RiseUp-এর একজন পর্যালোচক সদস্যের পরিচয় এবং ব্যবসা বা পেশার কাগজপত্র দেখেছেন। এতে ভুয়া প্রোফাইল এড়ানো যায়। এটি ব্যবসার ফলাফল বা ঝুঁকি বিচার করে না, তাই বিনিয়োগ নিরাপদ এমন নিশ্চয়তা নয়।",
            "Verified mane RiseUp er ekjon reviewer member er identity ar business ba professional document dekhechen. Ete fake profile erano jay. Eta business er result ba risk bichar kore na, tai investment safe emon guarantee na.",
            new("About RiseUp", "/about"), new("FAQ", "/faq"));
        yield return new("ai", "ai|এআই|artificial intelligence|write my pitch|score my pitch|rate my pitch|improve my pitch",
            "RiseUp’s AI never writes, improves or scores a pitch. It checks posts and pitch notes for unsafe text, suggests matches and helps answer questions here. It does not read private chats or approve documents.",
            "RiseUp-এর এআই পিচ লেখে না, উন্নত করে না, নম্বরও দেয় না। এটি পোস্ট ও পিচের নোটে ক্ষতিকর লেখা আছে কি না দেখে, মানানসই প্রোফাইল দেখায় এবং এখানে প্রশ্নের উত্তর দিতে সাহায্য করে। ব্যক্তিগত চ্যাট পড়ে না, কাগজপত্রও অনুমোদন করে না।",
            "RiseUp er AI pitch lekhe na, improve kore na, number o dey na. Eta post ar pitch note e khotikor lekha ache kina dekhe, match dekhay ar ekhane proshner uttor dite help kore. Private chat pore na, document o approve kore na.",
            new GuideLink("How it works", "/how-it-works"));
        yield return new("pricing", "pricing|price|prices|free|cost|fee|fees|subscription|ফ্রি|দাম|খরচ",
            "Joining is free, and investors pay nothing. Founders get 20 welcome credits when they are first verified. One delivered pitch costs 1 credit. More credits can be bought, and they never expire.",
            "যোগ দিতে টাকা লাগে না, বিনিয়োগকারীদের কোনো খরচ নেই। প্রতিষ্ঠাতারা প্রথমবার যাচাই হলে ২০টি ক্রেডিট পান। একটি পিচ পৌঁছালে ১ ক্রেডিট লাগে। আরও ক্রেডিট কেনা যায়, এগুলোর মেয়াদ শেষ হয় না।",
            "Join kora free, investor der kono khoroch nai. Founder ra prothom verified hole 20 ta credit pan. Ekta pitch deliver hole 1 credit lage. Aro credit kena jay, egulor meyad shesh hoy na.",
            new GuideLink("Pricing", "/pricing"));
        yield return new("advice", "should i invest|good investment|best investment|which startup to invest|profit|লাভ|labh",
            "RiseUp can’t tell you where to invest or predict a return. Compare profiles, read the pitch and documents, ask the founder questions and get independent advice. A verified badge is not a guarantee.",
            "কোথায় বিনিয়োগ করবেন বা কত লাভ হবে, তা RiseUp বলতে পারে না। প্রোফাইল তুলনা করুন, পিচ ও কাগজপত্র পড়ুন, প্রতিষ্ঠাতাকে প্রশ্ন করুন এবং স্বাধীন পরামর্শ নিন। ভেরিফাইড ব্যাজ কোনো নিশ্চয়তা নয়।",
            "Kothay invest korben ba koto labh hobe, ta RiseUp bolte pare na. Profile compare korun, pitch ar document porun, founder ke proshno korun ar independent poramorsho nin. Verified badge kono guarantee na.",
            new GuideLink("Browse startups", "/startups"));
    }
}
