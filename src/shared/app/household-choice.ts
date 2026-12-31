/** The adult's own household is listed first (SignInResult.households); the rest are ones they visit. */
export const householdChoiceLabel = (name: string, index: number) =>
  `${name} · ${index === 0 ? "Yours" : "Visiting"}`;
