// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

using Shutter.Core.Ai;
using Xunit;

namespace Shutter.Core.Tests;

/// Pop-ups say "you", even when the AI writes "the student". Same cases as MacBricker's Tests/main.swift.
public class AiTextTests
{
    [Theory]
    [InlineData("YouTube's home page is a mix, so the student's actual use here can't be told from the homepage alone.", "YouTube's home page is a mix, so your actual use here can't be told from the homepage alone.")]
    [InlineData("The student is watching a gaming stream, not doing their maths.", "You are watching a gaming stream, not doing your maths.")]
    [InlineData("The student clearly isn't revising.", "You clearly aren't revising.")]
    [InlineData("The student should say which topic they are revising.", "You should say which topic you are revising.")]
    [InlineData("This doesn\u2019t help the student.", "This doesn't help you.")]
    [InlineData("Nothing here fits the user\u2019s goals.", "Nothing here fits your goals.")]
    [InlineData("Ask the student to explain.", "Ask you to explain.")]
    [InlineData("The student's videos look fun, but they aren't maths.", "Your videos look fun, but they aren't maths.")]
    [InlineData("The student is watching gaming videos, and they aren't maths.", "You are watching gaming videos, and they aren't maths.")]
    [InlineData("The student says they are revising.", "You say you are revising.")]
    [InlineData("The person is watching a gaming stream, not writing their report.", "You are watching a gaming stream, not writing your report.")]
    [InlineData("This looks like a chat with the person in charge of payroll.", "This looks like a chat with the person in charge of payroll.")]
    [InlineData("The person on screen is playing chess.", "The person on screen is playing chess.")]
    [InlineData("This is a video about how the student is bullied.", "This is a video about how the student is bullied.")]
    [InlineData("You're on the student loans page, not your essay plan.", "You're on the student loans page, not your essay plan.")]
    [InlineData("The student union site isn't on your list.", "The student union site isn't on your list.")]
    [InlineData("\"The student is late\" looks like a drama.", "\"The student is late\" looks like a drama.")]
    [InlineData("These videos look fun, but they aren't maths.", "These videos look fun, but they aren't maths.")]
    [InlineData("This looks like a gaming video, not maths.", "This looks like a gaming video, not maths.")]
    [InlineData("", "")]
    public void SaysYou(string ai, string you) => Assert.Equal(you, AiText.AddressYou(ai));

    [Fact] public void TypedTextIsOneParagraphOfAtMostAThousand()
    {
        Assert.Equal("one two three", AiText.Tidy("one\r\ntwo\nthree"));
        Assert.Equal(1000, AiText.Tidy(new string('a', 5000)).Length);
    }
}
