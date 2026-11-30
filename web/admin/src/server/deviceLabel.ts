import type { Device } from '../api/types'

/** The length of the Device ID part that tells two devices with the same name apart. */
export const DEVICE_ID_PREFIX = 8

function sameName(a: string, b: string): boolean {
  return a.trim().toLocaleLowerCase('de-DE') === b.trim().toLocaleLowerCase('de-DE')
}

/**
 * The name of a device for the picker, the list and the removal. Two PCs can report the same machine name; then the
 * name gets the first 8 characters of the Device ID, for example "Kinder-PC (a1B2c3D4)", so the parent removes the
 * right one.
 */
export function deviceLabel(device: Device, devices: readonly Device[]): string {
  const twin = devices.some((d) => d.deviceId !== device.deviceId && sameName(d.name, device.name))
  return twin ? `${device.name} (${device.deviceId.slice(0, DEVICE_ID_PREFIX)})` : device.name
}
