The program loads our orders from input/orders.json into the classes in Orders.cs. Extend it so that it
writes an invoice for every order, each into a file of its own: output/invoice-2027-0041.pdf for the
order with the number 2027-0041, and so on.

Our customers are in Germany, so the invoices are in German and follow German habits: amounts look like
1.234,56 € and dates like 03.02.2027. The paper is A4. An invoice has, from top to bottom:

- The customer's address, each on a line of its own: company, contact person, street, postal code and
  city together. Not every customer has a contact person. Then the street follows right after the
  company, without an empty line.
- The heading "Rechnung 2027-0041", with the number of the order.
- "Datum: " and the date of the order.
- "Ihr Zeichen: " and the customer's reference. Leave the line out when the order has none.
- A table of the order lines with the columns "Pos." (1, 2, 3 and so on), "Artikel" (the product),
  "Menge" (the quantity, as 3 or 2,5), "Einzelpreis", "MwSt." (the tax rate, as 19 %) and "Betrag"
  (quantity times unit price). The amounts in the last column line up at the right. Some orders are
  long: the column names have to stand above the lines on every page. Some products have very long
  names, and we want to read them whole.
- Then the sums, each on a line with its amount: "Zwischensumme", the sum of the lines. "Rabatt 5 %",
  what the discount takes off, only when the order has one. "MwSt. 19 %" for each tax rate in the order,
  which is the tax on the lines with that rate after the discount, rounded to the cent. And
  "Gesamtbetrag", what the customer has to pay.
- "Hinweis: " and the note of the order. Leave the line out when there is none.

An order can have no lines at all. Its invoice has the sentence "Keine Positionen" in place of the
table and the sums.

At the bottom of every page: "Rechnung 2027-0041, Seite 1 von 3", with the numbers that are true for
that page.
