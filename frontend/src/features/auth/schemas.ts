import { z } from "zod";

// Mirrors the backend rules (ValidationRules.cs / IdentityOptions) so users see errors before submitting.

export const passwordSchema = z
  .string()
  .min(8, "Use at least 8 characters.")
  .max(128, "Use at most 128 characters.")
  .regex(/[A-Z]/, "Add an uppercase letter.")
  .regex(/[a-z]/, "Add a lowercase letter.")
  .regex(/[0-9]/, "Add a digit.")
  .regex(/[^a-zA-Z0-9]/, "Add a symbol, such as ! or #.");

export const emailSchema = z.string().trim().min(1, "Enter your email.").email("Enter a valid email address.");
export const nameSchema = z.string().trim().min(1, "Required.").max(64, "Use at most 64 characters.");

const RESERVED_SLUGS = ["api", "admin", "app", "auth", "www", "platform", "static", "assets", "help", "support", "hubs", "swagger"];

export const slugSchema = z
  .string()
  .regex(/^[a-z0-9](?:[a-z0-9-]{1,48}[a-z0-9])$/, "Use 3–50 lowercase letters, digits or hyphens.")
  .refine((s) => !RESERVED_SLUGS.includes(s), "This address is reserved. Try another.");

export const loginSchema = z.object({
  email: emailSchema,
  password: z.string().min(1, "Enter your password."),
});

export const registerOrganizationSchema = z.object({
  organizationName: z.string().trim().min(2, "Use at least 2 characters.").max(100),
  organizationSlug: slugSchema,
  firstName: nameSchema,
  lastName: nameSchema,
  email: emailSchema,
  password: passwordSchema,
});

export const registerCustomerSchema = z.object({
  firstName: nameSchema,
  lastName: nameSchema,
  email: emailSchema,
  password: passwordSchema,
});

export const forgotPasswordSchema = z.object({ email: emailSchema });

export const resetPasswordSchema = z
  .object({ newPassword: passwordSchema, confirmPassword: z.string() })
  .refine((v) => v.newPassword === v.confirmPassword, {
    path: ["confirmPassword"],
    message: "Passwords don't match.",
  });

export const acceptInvitationSchema = z.object({
  firstName: nameSchema,
  lastName: nameSchema,
  password: passwordSchema,
});

export type LoginValues = z.infer<typeof loginSchema>;
export type RegisterOrganizationValues = z.infer<typeof registerOrganizationSchema>;
export type RegisterCustomerValues = z.infer<typeof registerCustomerSchema>;
export type ForgotPasswordValues = z.infer<typeof forgotPasswordSchema>;
export type ResetPasswordValues = z.infer<typeof resetPasswordSchema>;
export type AcceptInvitationValues = z.infer<typeof acceptInvitationSchema>;
