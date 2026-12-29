// Server features this build uses only with a server whose Health lists them,
// each with the server release that introduced it. A gate stays only while
// some server from FLOOR_VERSION on lacks it.

export const FEATURES: Record<string, string> = {};

/** Whether the server whose Health is health lists feature name; an absent list lists none. */
export function hasFeature(health: unknown, name: string): boolean {
  const features = (health as { features?: unknown } | undefined)?.features;
  return Array.isArray(features) && features.includes(name);
}
