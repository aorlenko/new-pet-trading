import { useRef, useState } from "react";
import type { FormEvent } from "react";
import { formatAge, formatDesirability } from "../../../displayNumbers";
import { refreshSubscription } from "../../../refresh/subscription";
import type { TraderPanelSnapshot } from "../../CAP-04/Inventory/TraderPanel";
import account from "../../CAP-04/integration/traderPanel";
import { WorkspaceRowActions } from "../../CAP-01/Workspace/contributions";
import { useWorkspaceCommand, useWorkspaceQuery } from "../../CAP-01/Workspace/session";
import { petName } from "../../CAP-03/Lifecycle/petName";
import { describeShortfall, formatDollars, preparePurchase, purchaseMessages } from "./purchase";
import type { Breed, BreedSupply, DraftLine, NewSupplyBindings, PurchaseResult } from "./purchase";

export function NewSupplyView({ bindings }: { bindings: NewSupplyBindings }) {
  const dictionary = useWorkspaceQuery(bindings.dictionary, undefined);
  const supply = useWorkspaceQuery(bindings.supply, undefined);
  const breeds = dictionary.status === "ready" ? dictionary.data.breeds : [];
  const supplies = supply.status === "ready" ? supply.data.supplies : [];
  const [receipt, setReceipt] = useState<PurchaseResult>();

  return (
    <>
      <section>
        <h4>Pet dictionary</h4>
        {dictionary.status === "unavailable" && <p>Pet dictionary unavailable.</p>}
        {dictionary.status === "idle" && <p role="status">Loading pet dictionary…</p>}
        {dictionary.status === "error" && <p role="alert">Could not load the pet dictionary.</p>}
        {dictionary.status === "ready" && (breeds.length > 0
          ? (
            <div className="trader-workspace__table-scroll" role="region" aria-label="Pet dictionary columns" tabIndex={0}>
              <DictionaryTable breeds={breeds} />
            </div>
          )
          : <p>No breeds to display.</p>)}
      </section>
      <section>
        <h4>New supply</h4>
        {supply.status === "unavailable" && <p>New supply unavailable.</p>}
        {supply.status === "idle" && <p role="status">Loading new supply…</p>}
        {supply.status === "error" && <p role="alert">Could not load new supply.</p>}
        {supply.status === "ready" && (supplies.length > 0
          ? <SupplyTable supplies={supplies} />
          : <p>No supply counts to display.</p>)}
      </section>
      <section>
        <h4>Buy new pets</h4>
        {!bindings.purchase ? <p>Purchasing unavailable.</p>
          : <PurchaseForm breeds={breeds} supplies={supplies} binding={bindings.purchase} onPurchase={setReceipt} />}
        {receipt && <PurchaseReceipt receipt={receipt} />}
      </section>
    </>
  );
}

function DictionaryTable({ breeds }: { breeds: readonly Breed[] }) {
  return (
    <table aria-label="Pet dictionary">
      <thead>
        <tr>
          <th scope="col">Type</th>
          <th scope="col">Breed</th>
          <th scope="col">Lifespan (years)</th>
          <th scope="col">Initial desirability (1–10)</th>
          <th scope="col">Maintenance cost</th>
          <th scope="col">Initial health</th>
          <th scope="col">Initial age</th>
          <th scope="col">Fixed retail price</th>
        </tr>
      </thead>
      <tbody>
        {breeds.map(breed => (
          <tr key={breed.breedId}>
            <td>{breed.type}</td>
            <th scope="row">{breed.breed}</th>
            <td>{breed.lifespanYears}</td>
            <td>{formatDesirability(breed.startingDesirability)}</td>
            <td>{formatDollars(breed.maintenanceCost)}</td>
            <td>{breed.startingHealthPercent}%</td>
            <td>{formatAge(breed.startingAgeYears)}</td>
            <td>{formatDollars(breed.fixedRetailPrice)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function SupplyTable({ supplies }: { supplies: readonly BreedSupply[] }) {
  return (
    <table aria-label="New supply by breed">
      <thead><tr><th scope="col">Breed</th><th scope="col">Remaining</th></tr></thead>
      <tbody>
        {supplies.map(supply => (
          <tr key={supply.breedId}>
            <th scope="row">{supply.breed}</th>
            <td>
              {supply.newSupplyCount === 0 ? "0 (sold out)" : supply.newSupplyCount}
              <WorkspaceRowActions row={{ resource: "newSupply", breedId: supply.breedId }} />
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

interface PurchaseLine extends DraftLine {
  id: number;
}

function PurchaseForm({ breeds, supplies, binding, onPurchase }: {
  breeds: readonly Breed[];
  supplies: readonly BreedSupply[];
  binding: NonNullable<NewSupplyBindings["purchase"]>;
  onPurchase: (receipt?: PurchaseResult) => void;
}) {
  const purchase = useWorkspaceCommand(binding);
  const nextId = useRef(1);
  const [lines, setLines] = useState<PurchaseLine[]>([{ id: 0, breedId: "", quantity: "1" }]);
  const [messages, setMessages] = useState<string[]>([]);
  const [busy, setBusy] = useState(false);
  const pending = useRef(false);
  const [unconfirmed, setUnconfirmed] = useState<Breed[]>([]);
  const prepared = preparePurchase(lines, breeds, supplies);

  function updateLine(id: number, patch: Partial<DraftLine>) {
    setLines(current => current.map(line => line.id === id ? { ...line, ...patch } : line));
    setMessages([]);
  }

  function addLine() {
    const id = nextId.current++;
    setLines(current => [...current, { id, breedId: "", quantity: "1" }]);
    setMessages([]);
  }

  function removeLine(id: number) {
    setLines(current => current.filter(line => line.id !== id));
    setMessages([]);
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (pending.current || !prepared || prepared.shortfalls.length) return;

    pending.current = true;
    setBusy(true);
    setUnconfirmed([]);
    onPurchase(undefined);
    setMessages([]);
    try {
      const result = await purchase(prepared.request);
      if (result.status === "ready") {
        onPurchase(result.data);
        setLines([{ id: nextId.current++, breedId: "", quantity: "1" }]);
      } else if (result.status === "error") {
        if (result.error instanceof Error) {
          refreshSubscription.refetch(["newSupply"]);
          setUnconfirmed(breeds.filter(breed =>
            prepared.request.lines.some(line => line.breed === breed.breed)));
          setLines([{ id: nextId.current++, breedId: "", quantity: "1" }]);
        } else {
          setMessages(purchaseMessages(result.error));
        }
      }
    } finally {
      pending.current = false;
      setBusy(false);
    }
  }

  if (!breeds.length || !supplies.length) {
    return (
      <>
        <p>Purchasing requires the pet dictionary and new supply.</p>
        {unconfirmed.length > 0 && <AccountCheck breeds={unconfirmed} />}
      </>
    );
  }

  return (
    <form onSubmit={submit}>
      <fieldset disabled={busy}>
        <legend>Purchase lines</legend>
        {lines.map(({ id, breedId, quantity }, index) => (
          <div key={id}>
            <label>
              Breed {index + 1}
              <select required value={breedId} onChange={event => updateLine(id, { breedId: event.target.value })}>
                <option value="">Choose a breed</option>
                {breeds.map(breed => <option value={breed.breedId} key={breed.breedId}>{breed.breed}</option>)}
              </select>
            </label>
            <label>
              Quantity {index + 1}
              <input type="number" min="1" step="1" required value={quantity}
                onChange={event => updateLine(id, { quantity: event.target.value })} />
            </label>
            <button type="button" disabled={lines.length === 1} onClick={() => removeLine(id)}>
              Remove line {index + 1}
            </button>
          </div>
        ))}
        <button type="button" onClick={addLine}>Add breed line</button>
        <p>Combined retail cost <output>{prepared ? formatDollars(prepared.totalRetailPrice) : "—"}</output></p>
        {prepared?.shortfalls.map(shortfall => <p key={shortfall.breed}>{describeShortfall(shortfall)}</p>)}
        <button type="submit" disabled={!prepared || prepared.shortfalls.length > 0}>
          {busy ? "Purchasing…" : "Purchase pets"}
        </button>
      </fieldset>
      {unconfirmed.length > 0 && <AccountCheck breeds={unconfirmed} />}
      {messages.length > 0 && <div role="alert">{messages.map(message => <p key={message}>{message}</p>)}</div>}
    </form>
  );
}

function AccountCheck({ breeds }: { breeds: Breed[] }) {
  const panel = useWorkspaceQuery<void, TraderPanelSnapshot>(account.traderPanel, undefined);
  return (
    <div role="alert">
      <p>Receipt unavailable. Check your account before buying again. No retry was sent.</p>
      {panel.status === "idle" && <p>Refreshing your account…</p>}
      {panel.status === "ready" ? (
        <>
          <p>Available cash now {formatDollars(panel.data.availableCash)}</p>
          {breeds.map(({ breedId, breed }) => (
            <p key={breedId}>{breed} owned now: {
              panel.data.inventory.filter(pet => pet.lifecycle.breedId === breedId).length
            }</p>
          ))}
        </>
      ) : panel.status !== "idle" && <p>Account refresh failed. Check the Dashboard.</p>}
    </div>
  );
}

function PurchaseReceipt({ receipt }: { receipt: PurchaseResult }) {
  return (
    <section aria-label="Last successful purchase">
      <p role="status">Purchased {receipt.pets.length} {receipt.pets.length === 1 ? "pet" : "pets"} for {formatDollars(receipt.totalRetailPrice)}.</p>
      <p>Available cash after purchase {formatDollars(receipt.availableCash)}</p>
      <ul aria-label="Purchased pets">
        {receipt.pets.map(pet => <li key={pet.petId}>{petName(pet.petId)} ({pet.breed})</li>)}
      </ul>
      <ul aria-label="Remaining stock after purchase">
        {receipt.supplies.map(supply => (
          <li key={supply.breedId}>{supply.breed}: {supply.newSupplyCount} remaining</li>
        ))}
      </ul>
    </section>
  );
}
