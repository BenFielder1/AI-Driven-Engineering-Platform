/** FR-589, FR-592 (1.1.0): copy for Settings → Profile's picture and personal channels. Import from `@/lib/errors`, never from here. */
import { ApiError } from "./api-error";
import { errorMessages } from "./codes";
import { errorMessage } from "./messages";

/** The reasons `AVATAR_INVALID` carries (backend `AvatarRejection`, snake_case). */
export const avatarRejectionReasons = ["empty", "too_large", "unsupported_type", "animated", "too_many_pixels", "unreadable"] as const;
export type AvatarRejectionReason = (typeof avatarRejectionReasons)[number];

/** What went wrong with the picture, said after the general rule. */
const avatarReasonCopy: Record<AvatarRejectionReason, string> = {
  empty: "Choose a picture to upload.",
  too_large: "This picture is larger than 2 MB.",
  unsupported_type: "This file isn't a JPEG, PNG or WebP picture.",
  animated: "Animated pictures can't be used.",
  too_many_pixels: "This picture is larger than 4096 × 4096 pixels.",
  unreadable: "This picture can't be read. Try saving it again, or choose another.",
};

/** Upload limits shown to the user and checked before sending (the server decides; SPEC FR-589). */
export const AVATAR_MAX_BYTES = 2 * 1024 * 1024;
export const AVATAR_TYPES = ["image/jpeg", "image/png", "image/webp"] as const;

export function isAvatarRejectionReason(value: unknown): value is AvatarRejectionReason {
  return typeof value === "string" && (avatarRejectionReasons as readonly string[]).includes(value);
}

/** "Use a JPEG, PNG or WebP picture up to 2 MB." followed by the reason's detail, when there is one. */
export function avatarRejectionMessage(reason: string | null | undefined): string {
  return isAvatarRejectionReason(reason)
    ? `${errorMessages.AVATAR_INVALID} ${avatarReasonCopy[reason]}`
    : errorMessages.AVATAR_INVALID;
}

/**
 * Copy for a failed upload or removal: `AVATAR_INVALID` with its reason; `RATE_LIMITED` (10 uploads per 10 minutes)
 * names the wait; anything else the shared copy.
 */
export function avatarErrorMessage(error: unknown): string {
  if (error instanceof ApiError && error.errorCode === "AVATAR_INVALID") {
    return avatarRejectionMessage(error.reason);
  }
  return errorMessage(error, "avatarUpload");
}

/** FR-592: copy for a failed save of a personal channel, with the limit (`maxPersonalChannels`) in LIMIT_EXCEEDED. */
export function personalChannelErrorMessage(error: unknown, maxChannels: number): string {
  return errorMessage(error, "personalChannel").replaceAll("{max}", String(maxChannels));
}
