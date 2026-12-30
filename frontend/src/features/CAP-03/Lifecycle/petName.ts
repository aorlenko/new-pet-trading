// Keep these word lists and their order stable so previously displayed names stay the same.
const givenNames = [
  "Alfie", "Archie", "Basil", "Bean", "Birdie", "Biscuit", "Bonnie", "Button",
  "Clover", "Coco", "Daisy", "Dot", "Echo", "Fig", "Finch", "Frankie",
  "Ginger", "Hazel", "Honey", "Indigo", "Ivy", "Jasper", "Juno", "Kiwi",
  "Lemon", "Louie", "Luna", "Mango", "Maple", "Milo", "Mint", "Mochi",
  "Moss", "Nellie", "Nori", "Ollie", "Onyx", "Opal", "Otis", "Pancake",
  "Peaches", "Peanut", "Pepper", "Pippin", "Plum", "Poppy", "Pumpkin", "Remy",
  "Roo", "Rosie", "Ruby", "Sage", "Scout", "Skye", "Sprout", "Sunny",
  "Taffy", "Teddy", "Thistle", "Toffee", "Twig", "Waffle", "Willow", "Ziggy",
];

const surnameStarts = [
  "Alder", "Amber", "Apple", "Ash", "Aspen", "Bay", "Beech", "Birch",
  "Blue", "Bramble", "Briar", "Butter", "Cedar", "Cherry", "Chestnut", "Cloud",
  "Coral", "Cricket", "Dawn", "Dew", "Elm", "Ember", "Ever", "Fern",
  "Fox", "Frost", "Glen", "Gold", "Hawthorn", "Hedge", "Holly", "Juniper",
  "Lark", "Lavender", "Leaf", "Lilac", "Lily", "Marble", "Meadow", "Moon",
  "Morning", "Night", "Oak", "Olive", "Orchid", "Pebble", "Pine", "Rain",
  "Reed", "River", "Rose", "Rowan", "Sea", "Silver", "Snow", "Star",
  "Stone", "Summer", "Sun", "Swan", "Tansy", "Velvet", "Wild", "Winter",
];

const surnameEnds = [
  "bank", "beam", "bell", "berry", "blossom", "breeze", "bridge", "brook",
  "burrow", "camp", "cove", "crest", "dale", "dance", "drop", "dust",
  "edge", "fall", "field", "fin", "flame", "flight", "flower", "ford",
  "garden", "gate", "glade", "glass", "gleam", "grove", "haven", "heart",
  "hill", "hollow", "lake", "lane", "light", "mere", "mist", "nest",
  "park", "patch", "path", "petal", "point", "pool", "ridge", "root",
  "rush", "shade", "shore", "side", "song", "spark", "spring", "step",
  "tail", "tide", "trail", "vale", "view", "watch", "wing", "wood",
];

export function petName(petId: string): string {
  if (typeof petId !== "string" || !petId) return "Unnamed pet";

  // Hash the immutable pet ID so the name is available even from historical bids.
  let hash = 2166136261;
  for (let index = 0; index < petId.length; index++) {
    hash = Math.imul(hash ^ petId.charCodeAt(index), 16777619);
  }
  const givenName = givenNames[(hash >>> 26) & 63];
  const surnameStart = surnameStarts[(hash >>> 16) & 63];
  const surnameEnd = surnameEnds[(hash >>> 6) & 63];
  return `${givenName} ${surnameStart}${surnameEnd}`;
}
