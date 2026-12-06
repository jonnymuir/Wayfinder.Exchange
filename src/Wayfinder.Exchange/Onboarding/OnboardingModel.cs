namespace Wayfinder.Exchange.Onboarding;

/// <summary>An onboarding's three files, read, and the new system's schema when there is a database to read it from.</summary>
internal sealed record OnboardingModel(SourceProfile Profile, OnboardingMapping Mapping, OnboardingDefinition Onboarding, DatabaseSchema? Schema = null);
