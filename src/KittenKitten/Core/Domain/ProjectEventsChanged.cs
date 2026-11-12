namespace MeOwVERsE.KittenKitten.Core.Domain;

/// <summary>Project-local wake-up after an events transaction commits; carries no business payload.</summary>
public readonly record struct ProjectEventsChanged;
