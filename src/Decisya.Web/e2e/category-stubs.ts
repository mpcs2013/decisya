import { expect, type Page } from '@playwright/test';
import type {
  StarterSetLanguage,
  WireCategory,
  WireCategoryList,
  WireStarterSetLanguage,
  WireSubcategory,
} from '../src/api/ledger';
import {
  ADD_SUBCATEGORY_ACTION,
  CANCEL_DELETE,
  DELETE_ACTION,
  ENTRY_GONE,
  MOVE_ACTION,
  NAME_IN_USE,
  NO_MOVE_TARGET,
  RENAME_ACTION,
  STARTER_ACCEPT,
  STARTER_HEADING,
  STARTER_UNAVAILABLE,
  SUBMIT_CREATE_CATEGORY,
  SUBMIT_RENAME,
  WRITE_FAILED,
  categoryLimitText,
} from '../src/categories/messages';
import type { CATEGORIES_STATES } from './audited-pages';
import { hasXsrfHeader, stubCapabilities, stubRole, type Outcome, type RoleStub } from './ledger-stubs';
import { signIn } from './support';

// Stubbed API answers for the categories (#461 G2 D8, layer 1). Test-only: never imported by src/.
// The bodies are typed against the client's wire types, so a contract drift breaks the e2e
// typecheck. The routes match the category paths exactly and are registered after stubLedger.

export const ID_BILLS = 'b1000000-0000-4000-8000-000000000001';
export const ID_TRAVEL_CATEGORY = 'b1000000-0000-4000-8000-000000000002';
export const ID_TRANSPORT = 'b1000000-0000-4000-8000-000000000003';
export const ID_GAS = 'b2000000-0000-4000-8000-000000000001';
export const ID_WATER = 'b2000000-0000-4000-8000-000000000002';
export const ID_TRAVEL_WATER = 'b2000000-0000-4000-8000-000000000003';
export const ID_ELECTRICITY = 'b2000000-0000-4000-8000-000000000004';
/** An id no stubbed list holds. */
export const ID_UNKNOWN = 'b9000000-0000-4000-8000-000000000009';

export interface EntrySeed {
  readonly id: string;
  readonly name: string;
  readonly transactionCount: number;
  /** The signed-in person's own mark (#463); unset is not a favourite. */
  readonly favourite?: boolean;
}
export interface CategorySeed extends EntrySeed {
  readonly subcategories: readonly EntrySeed[];
}

/** The entry, marked as a favourite. */
export function marked<T extends EntrySeed>(entry: T): T {
  return { ...entry, favourite: true };
}

/** billsList() with a mark on both levels: "Bills" and its "Water"; "gas" and "Travel" have none. */
export function favouritesList(): CategorySeed[] {
  return [
    marked(seed(ID_BILLS, 'Bills', [sub(ID_GAS, 'gas', 1), marked(sub(ID_WATER, 'Water', 12))], 13)),
    seed(ID_TRAVEL_CATEGORY, 'Travel'),
  ];
}

export function seed(
  id: string,
  name: string,
  subcategories: readonly EntrySeed[] = [],
  transactionCount = 0,
): CategorySeed {
  return { id, name, transactionCount, subcategories };
}

export function sub(id: string, name: string, transactionCount = 0): EntrySeed {
  return { id, name, transactionCount };
}

/** "Bills" with "gas" and "Water", and "Travel" with none, in the server's order. */
export function billsList(): CategorySeed[] {
  return [
    seed(ID_BILLS, 'Bills', [sub(ID_GAS, 'gas', 1), sub(ID_WATER, 'Water', 12)], 13),
    seed(ID_TRAVEL_CATEGORY, 'Travel'),
  ];
}

type StarterRow = readonly [string, readonly [string, string, string]];

function starterLanguage(language: StarterSetLanguage, rows: readonly StarterRow[]): WireStarterSetLanguage {
  return { language, categories: rows.map(([name, subcategories]) => ({ name, subcategories })) };
}

/** G1's four name sets, as the server's list answer carries them while the offer is open. */
export const STARTER_SET: readonly WireStarterSetLanguage[] = [
  starterLanguage('en', [
    ['Home', ['Rent or mortgage', 'Furnishings', 'Maintenance']],
    ['Bills & Utilities', ['Electricity', 'Water & Sewer', 'Internet & Mobile']],
    ['Food', ['Groceries', 'Restaurants', 'Takeaway']],
    ['Transport', ['Public transport', 'Fuel', 'Car costs']],
  ]),
  starterLanguage('de', [
    ['Wohnen', ['Miete oder Hypothek', 'Einrichtung', 'Unterhalt']],
    ['Rechnungen & Nebenkosten', ['Strom', 'Wasser & Abwasser', 'Internet & Telefon']],
    ['Essen', ['Lebensmittel', 'Restaurants', 'Essen zum Mitnehmen']],
    ['Mobilität', ['Öffentliche Verkehrsmittel', 'Benzin', 'Autokosten']],
  ]),
  starterLanguage('fr', [
    ['Logement', ['Loyer ou crédit immobilier', 'Ameublement', 'Entretien']],
    ['Factures et charges', ['Électricité', 'Eau et assainissement', 'Internet et mobile']],
    ['Alimentation', ['Courses', 'Restaurants', 'Plats à emporter']],
    ['Transports', ['Transports en commun', 'Carburant', 'Frais de voiture']],
  ]),
  starterLanguage('pt', [
    ['Habitação', ['Renda ou crédito à habitação', 'Mobiliário', 'Manutenção']],
    ['Faturas e serviços', ['Eletricidade', 'Água e saneamento', 'Internet e telemóvel']],
    ['Alimentação', ['Supermercado', 'Restaurantes', 'Take-away']],
    ['Transportes', ['Transportes públicos', 'Combustível', 'Despesas com o carro']],
  ]),
];

export interface CategoryWrite {
  readonly method: string;
  readonly path: string;
  /** The parsed JSON body, or null when the request had none. */
  readonly body: unknown;
  readonly xsrf: boolean;
  readonly confirm: string | null;
}

export interface CategoryStub {
  categories: CategorySeed[];
  limit: number | null;
  subcategoryLimit: number | null;
  /** The open offer, or null. The list carries it only while there is no category, as the server does. */
  starterSet: readonly WireStarterSetLanguage[] | null;
  /** When set, decides every read of the list. */
  listOutcome: Outcome | null;
  /** When it returns an answer, that answers the write and nothing changes. */
  writeOutcome: ((write: CategoryWrite) => Outcome | null | Promise<Outcome | null>) | null;
  listCount: number;
  readonly writes: CategoryWrite[];
}

export function categoryProblem(status: number, extra: Record<string, unknown> = {}): Outcome {
  return { status, body: { status, title: 'x', traceId: 'x', ...extra } };
}

function wireSubcategory(categoryId: string, entry: EntrySeed): WireSubcategory {
  return {
    id: entry.id,
    categoryId,
    name: entry.name,
    transactionCount: entry.transactionCount,
    favourite: entry.favourite ?? false,
  };
}

function wireCategory(stub: CategoryStub, category: CategorySeed): WireCategory {
  return {
    id: category.id,
    name: category.name,
    transactionCount: category.transactionCount,
    subcategories: category.subcategories.map((entry) => wireSubcategory(category.id, entry)),
    subcategoryUsage: { used: category.subcategories.length, limit: stub.subcategoryLimit },
    favourite: category.favourite ?? false,
  };
}

function wireList(stub: CategoryStub): WireCategoryList {
  return {
    categories: stub.categories.map((category) => wireCategory(stub, category)),
    usage: { used: stub.categories.length, limit: stub.limit },
    starterSet: stub.categories.length === 0 ? stub.starterSet : null,
  };
}

const CATEGORY_API = /^\/api\/ledger\/(categories|subcategories)(?:\/([0-9a-f-]{36})(\/name|\/subcategories|\/category|\/favourite)?)?$/;
const STARTER_API = /^\/api\/ledger\/category-starter-set\/(accept|decline)$/;

let created = 0;
function newId(): string {
  created += 1;
  return `b3000000-0000-4000-8000-${String(created).padStart(12, '0')}`;
}

/** Applies a write as the server does and gives its success answer. */
function apply(stub: CategoryStub, write: CategoryWrite): Outcome {
  const starter = STARTER_API.exec(write.path)?.[1];
  if (starter !== undefined) {
    if (starter === 'accept') {
      const language = (write.body as { language?: string } | null)?.language;
      const chosen = stub.starterSet?.find((set) => set.language === language);
      stub.categories = (chosen?.categories ?? []).map((category) =>
        seed(
          newId(),
          category.name,
          category.subcategories.map((name) => sub(newId(), name)),
        ),
      );
    }
    stub.starterSet = null;
    return { status: 204, body: null };
  }
  const match = CATEGORY_API.exec(write.path);
  const level = match?.[1];
  const id = match?.[2];
  const suffix = match?.[3];
  const body = (write.body ?? {}) as { name?: string; categoryId?: string };
  const name = (body.name ?? '').trim();
  const parent = stub.categories.find((category) => category.subcategories.some((entry) => entry.id === id));
  const entry = parent?.subcategories.find((candidate) => candidate.id === id);
  const category = stub.categories.find((candidate) => candidate.id === id);
  const replace = (next: CategorySeed): void => {
    stub.categories = stub.categories.map((candidate) => (candidate.id === next.id ? next : candidate));
  };

  // A mark or unmark (#463): before the deletes, because an unmark is also a DELETE.
  if (suffix === '/favourite') {
    const favourite = write.method === 'PUT';
    if (level === 'categories' && category !== undefined) {
      replace({ ...category, favourite });
      return { status: 204, body: null };
    }
    if (level === 'subcategories' && parent !== undefined && entry !== undefined) {
      replace({
        ...parent,
        subcategories: parent.subcategories.map((candidate) =>
          candidate.id === id ? { ...candidate, favourite } : candidate,
        ),
      });
      return { status: 204, body: null };
    }
    return categoryProblem(404);
  }
  if (level === 'categories' && id === undefined && write.method === 'POST') {
    const made = seed(newId(), name);
    stub.categories = [...stub.categories, made];
    return { status: 201, body: wireCategory(stub, made) };
  }
  if (level === 'categories' && category !== undefined) {
    if (write.method === 'DELETE') {
      stub.categories = stub.categories.filter((candidate) => candidate.id !== category.id);
      return { status: 204, body: null };
    }
    if (suffix === '/name') {
      const renamed = { ...category, name };
      replace(renamed);
      return { status: 200, body: wireCategory(stub, renamed) };
    }
    const made = sub(newId(), name);
    replace({ ...category, subcategories: [...category.subcategories, made] });
    return { status: 201, body: wireSubcategory(category.id, made) };
  }
  if (level === 'subcategories' && parent !== undefined && entry !== undefined) {
    const without = { ...parent, subcategories: parent.subcategories.filter((candidate) => candidate.id !== id) };
    if (write.method === 'DELETE') {
      replace(without);
      return { status: 204, body: null };
    }
    if (suffix === '/name') {
      const renamed = { ...entry, name };
      replace({
        ...parent,
        subcategories: parent.subcategories.map((candidate) => (candidate.id === id ? renamed : candidate)),
      });
      return { status: 200, body: wireSubcategory(parent.id, renamed) };
    }
    const target = stub.categories.find((candidate) => candidate.id === body.categoryId);
    if (target !== undefined) {
      replace(without);
      replace({ ...target, subcategories: [...target.subcategories, entry] });
      return { status: 200, body: wireSubcategory(target.id, entry) };
    }
  }
  return categoryProblem(404);
}

export async function stubCategories(
  page: Page,
  categories: readonly CategorySeed[] = billsList(),
): Promise<CategoryStub> {
  const stub: CategoryStub = {
    categories: [...categories],
    limit: 5,
    subcategoryLimit: 5,
    starterSet: null,
    listOutcome: null,
    writeOutcome: null,
    listCount: 0,
    writes: [],
  };

  await page.route(
    (url) => CATEGORY_API.test(url.pathname) || STARTER_API.test(url.pathname),
    async (route) => {
      const request = route.request();
      const path = new URL(request.url()).pathname;
      const method = request.method();
      let outcome: Outcome;
      if (method === 'GET') {
        stub.listCount += 1;
        outcome = stub.listOutcome ?? { status: 200, body: wireList(stub) };
      } else {
        const headers = await request.allHeaders();
        const write: CategoryWrite = {
          method,
          path,
          body: request.postData() === null ? null : (request.postDataJSON() as unknown),
          xsrf: await hasXsrfHeader(request),
          confirm: headers['decisya-confirm'] ?? null,
        };
        stub.writes.push(write);
        const chosen = stub.writeOutcome === null ? null : await stub.writeOutcome(write);
        outcome = chosen ?? apply(stub, write);
      }
      if (outcome.status === 204) {
        await route.fulfill({ status: 204 });
        return;
      }
      await route.fulfill({
        status: outcome.status,
        contentType: outcome.status >= 400 ? 'application/problem+json' : 'application/json',
        body: JSON.stringify(outcome.body),
      });
    },
  );

  return stub;
}

// ---------------------------------------------------------------------------------------------
// Locators and the page helpers
// ---------------------------------------------------------------------------------------------

/** An entry's control by its full accessible name: "Rename Water, in Bills". */
export function control(page: Page, name: string): ReturnType<Page['getByRole']> {
  return page.getByRole('button', { name, exact: true });
}

export function categoryHeading(page: Page, name: string): ReturnType<Page['getByRole']> {
  return page.getByRole('heading', { level: 3, name, exact: true });
}

export function listHeadingOfCategories(page: Page): ReturnType<Page['getByRole']> {
  return page.getByRole('heading', { level: 2, name: 'Your categories', exact: true });
}

export function categoryStatus(page: Page): ReturnType<Page['locator']> {
  return page.locator('main .status-message');
}

/** Stubs the manifest, the role and the list, signs in and opens /categories with the list on screen. */
export async function openCategories(
  page: Page,
  baseURL: string,
  options: {
    readonly categories?: readonly CategorySeed[];
    readonly role?: RoleStub;
    readonly prepare?: (stub: CategoryStub) => void;
  } = {},
): Promise<CategoryStub> {
  await stubCapabilities(page);
  await stubRole(page, options.role ?? 'owner');
  const stub = await stubCategories(page, options.categories ?? billsList());
  options.prepare?.(stub);
  await signIn(page, baseURL, 'dev-alice');
  await page.goto('/categories');
  await expect(page.getByRole('heading', { level: 1, name: 'Categories', exact: true })).toBeVisible();
  if (stub.listOutcome === null) {
    await expect(page.locator('.limit-use')).toBeVisible();
  }
  return stub;
}

// ---------------------------------------------------------------------------------------------
// The twenty-one axe states of /categories (#461 D8, #462 R-W47, #463)
// ---------------------------------------------------------------------------------------------

export type CategoriesAxeState = (typeof CATEGORIES_STATES)[number];

/** The offer's section, by its heading. */
export function starterOffer(page: Page): ReturnType<Page['getByRole']> {
  return page.getByRole('region', { name: STARTER_HEADING, exact: true });
}

/** An owner's empty categories page with the offer open, on screen. */
export async function openStarterOffer(
  page: Page,
  baseURL: string,
  prepare?: (stub: CategoryStub) => void,
): Promise<CategoryStub> {
  const stub = await openCategories(page, baseURL, {
    categories: [],
    prepare: (prepared) => {
      prepared.starterSet = STARTER_SET;
      prepare?.(prepared);
    },
  });
  await expect(starterOffer(page)).toBeVisible();
  return stub;
}

/** The offer with the names of one language chosen. */
async function reachOfferIn(page: Page, baseURL: string, label: string, firstName: string): Promise<void> {
  await openStarterOffer(page, baseURL);
  await starterOffer(page).getByRole('radio', { name: label, exact: true }).check();
  await expect(starterOffer(page).getByText(firstName, { exact: true })).toBeVisible();
}

/** Brings /categories into one audited state. Each asserts its own state before axe runs. */
export async function reachCategoriesState(page: Page, baseURL: string, state: CategoriesAxeState): Promise<void> {
  switch (state) {
    case 'categories-empty': {
      await openCategories(page, baseURL, { categories: [] });
      await expect(page.getByText('0 of 5 categories used')).toBeVisible();
      return;
    }
    case 'categories-listed-owner': {
      await openCategories(page, baseURL);
      await expect(control(page, `${RENAME_ACTION} Bills`)).toBeVisible();
      return;
    }
    case 'categories-member': {
      await openCategories(page, baseURL, { role: 'member' });
      await expect(control(page, `${ADD_SUBCATEGORY_ACTION} to Bills`)).toBeVisible();
      await expect(control(page, `${RENAME_ACTION} Bills`)).toHaveCount(0);
      return;
    }
    case 'categories-form-error': {
      await openCategories(page, baseURL, {
        prepare: (stub) => {
          stub.writeOutcome = () => categoryProblem(409, { code: 'ledger.category_name_in_use' });
        },
      });
      await page.getByLabel('Category name', { exact: true }).fill('Bills');
      await control(page, SUBMIT_CREATE_CATEGORY).click();
      await expect(page.getByText(NAME_IN_USE)).toBeVisible();
      return;
    }
    case 'categories-limit-reached': {
      await openCategories(page, baseURL, {
        prepare: (stub) => {
          stub.writeOutcome = () => categoryProblem(409, { code: 'ledger.category_limit_reached', limit: 5 });
        },
      });
      await page.getByLabel('Category name', { exact: true }).fill('One more');
      await control(page, SUBMIT_CREATE_CATEGORY).click();
      await expect(page.getByText(categoryLimitText(5))).toBeVisible();
      return;
    }
    case 'categories-rename-open': {
      await openCategories(page, baseURL);
      await control(page, `${RENAME_ACTION} Bills`).click();
      await expect(control(page, SUBMIT_RENAME)).toBeVisible();
      return;
    }
    case 'categories-move-open': {
      await openCategories(page, baseURL);
      await control(page, `${MOVE_ACTION} Water, in Bills`).click();
      await expect(page.getByLabel('Move Water to', { exact: true })).toBeFocused();
      return;
    }
    case 'categories-move-nowhere': {
      await openCategories(page, baseURL, {
        categories: [seed(ID_BILLS, 'Bills', [sub(ID_WATER, 'Water')])],
      });
      await control(page, `${MOVE_ACTION} Water, in Bills`).click();
      await expect(page.getByText(NO_MOVE_TARGET)).toBeVisible();
      return;
    }
    case 'categories-delete-open': {
      await openCategories(page, baseURL);
      await control(page, `${DELETE_ACTION} Bills`).click();
      await expect(control(page, CANCEL_DELETE)).toBeFocused();
      return;
    }
    case 'categories-entry-gone': {
      await openCategories(page, baseURL, {
        prepare: (stub) => {
          stub.writeOutcome = () => categoryProblem(404);
        },
      });
      await control(page, `${RENAME_ACTION} Bills`).click();
      await page.getByLabel('New name for Bills', { exact: true }).fill('Invoices');
      await control(page, SUBMIT_RENAME).click();
      await expect(page.getByText(ENTRY_GONE)).toBeVisible();
      return;
    }
    case 'categories-list-failed': {
      await openCategories(page, baseURL, {
        prepare: (stub) => {
          stub.listOutcome = categoryProblem(500);
        },
      });
      await expect(page.getByRole('alert')).toBeVisible();
      return;
    }
    case 'categories-offer-en': {
      await reachOfferIn(page, baseURL, 'English', 'Home');
      return;
    }
    case 'categories-offer-de': {
      await reachOfferIn(page, baseURL, 'Deutsch', 'Wohnen');
      return;
    }
    case 'categories-offer-fr': {
      await reachOfferIn(page, baseURL, 'Français', 'Logement');
      return;
    }
    case 'categories-offer-pt': {
      await reachOfferIn(page, baseURL, 'Português', 'Habitação');
      return;
    }
    case 'categories-offer-stale': {
      const stub = await openStarterOffer(page, baseURL);
      stub.writeOutcome = () => {
        stub.starterSet = null;
        return categoryProblem(409, { code: 'ledger.starter_set_unavailable' });
      };
      await control(page, STARTER_ACCEPT).click();
      await expect(page.getByRole('alert')).toHaveText(STARTER_UNAVAILABLE);
      await expect(starterOffer(page)).toHaveCount(0);
      return;
    }
    case 'categories-offer-failed': {
      await openStarterOffer(page, baseURL, (stub) => {
        stub.writeOutcome = () => categoryProblem(500);
      });
      await control(page, STARTER_ACCEPT).click();
      await expect(page.getByRole('alert')).toHaveText(WRITE_FAILED);
      await expect(starterOffer(page)).toBeVisible();
      return;
    }
    case 'categories-member-offer-hidden': {
      const roleRead = page.waitForResponse((response) => new URL(response.url()).pathname === '/api/tenancy/me');
      await openCategories(page, baseURL, {
        categories: [],
        role: 'member',
        prepare: (stub) => {
          stub.starterSet = STARTER_SET;
        },
      });
      await roleRead;
      await expect(control(page, SUBMIT_CREATE_CATEGORY)).toBeVisible();
      await expect(starterOffer(page)).toHaveCount(0);
      return;
    }
    case 'categories-favourites-owner': {
      await openCategories(page, baseURL, { categories: favouritesList() });
      await expect(control(page, `${RENAME_ACTION} Bills`)).toBeVisible();
      await expect(control(page, 'Favourite Bills')).toHaveAttribute('aria-pressed', 'true');
      await expect(control(page, 'Favourite Water, in Bills')).toHaveAttribute('aria-pressed', 'true');
      await expect(control(page, 'Favourite gas, in Bills')).toHaveAttribute('aria-pressed', 'false');
      return;
    }
    case 'categories-favourites-member': {
      await openCategories(page, baseURL, { categories: favouritesList(), role: 'member' });
      await expect(control(page, `${ADD_SUBCATEGORY_ACTION} to Bills`)).toBeVisible();
      await expect(control(page, `${RENAME_ACTION} Bills`)).toHaveCount(0);
      await expect(control(page, 'Favourite Bills')).toHaveAttribute('aria-pressed', 'true');
      await expect(control(page, 'Favourite Travel')).toHaveAttribute('aria-pressed', 'false');
      return;
    }
    case 'categories-favourite-gone': {
      await openCategories(page, baseURL, {
        prepare: (stub) => {
          stub.writeOutcome = () => categoryProblem(404);
        },
      });
      await control(page, 'Favourite Bills').click();
      await expect(page.getByText(ENTRY_GONE)).toBeVisible();
      await expect(listHeadingOfCategories(page)).toBeFocused();
      return;
    }
  }
}
