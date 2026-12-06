namespace Wayfinder.Exchange.Onboarding;

/// <summary>An onboarding's three files, read: the source profile, the mapping, and the onboarding itself.</summary>
internal sealed record OnboardingModel(SourceProfile Profile, OnboardingMapping Mapping, OnboardingDefinition Onboarding);
