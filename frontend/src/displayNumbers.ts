const dollars = new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" });
const desirability = new Intl.NumberFormat("en-US", {
  minimumFractionDigits: 1,
  maximumFractionDigits: 1,
});
// Match the year length used to calculate the API's fractional ages.
const daysPerYear = 365.25;

export function formatAge(ageYears: number) {
  if (ageYears < 1) {
    const days = Math.round(ageYears * daysPerYear);
    return `${days} ${days === 1 ? "day" : "days"}`;
  }
  const years = Math.round(ageYears);
  return `${years} ${years === 1 ? "year" : "years"}`;
}

export function formatDesirability(value: number) {
  return desirability.format(value);
}

export function formatDollars(amount: number) {
  return dollars.format(amount);
}

// Keep server-authored wording and format the known amount embedded in it.
export function formatPriceInMessage(message: string, price: number) {
  return message.replace(/\$(\d+(?:,\d{3})*(?:\.\d+)?)/g, (original, digits: string) =>
    Number(digits.replaceAll(",", "")) === price ? formatDollars(price) : original,
  );
}
