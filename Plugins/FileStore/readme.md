# FileStore

Sell files in DigiShop. Products with files are delivered as downloads, and products without files stay normal shipped products, so a shop can sell both.

## Setup

1. Install DigiShop 2.6.6 or newer, then this plugin.
2. Make the product in DigiShop as usual.
3. Open **Product files** in the admin menu, choose the product and upload the file. Keep **This product is only a file** ticked so checkout doesn't ask for an address or shipping. A product can have more than one file.

The **Delivery** column switches a product between **Shipped** and **Download only** at any time, for example for a printed book that also comes with a PDF.

## What buyers get

Once the order is paid, the order page shows a **Your downloads** list. Before that, it says the links appear after payment.

Download links are signed with a secret key kept on the server, and each one names a single file of a single order and stops working after **Download link lifetime** (10 minutes by default). A link doesn't contain the order's private key, so a shared or leaked link can't open the order and goes dead on its own. Buyers get fresh links every time they open their order page. A link also only works while the order is paid, processing, shipped or completed, so a cancelled or refunded order loses its downloads, and each download counts toward **Downloads per file**.

## Settings

- **Largest upload (MB):** default 200. A web server in front of the site, such as nginx (`client_max_body_size`), may need its own limit raised too.
- **Downloads per file:** how many times each buyer can download each file. 0 means no limit.
- **Download link lifetime (minutes):** default 10, from 1 to 1440.
- **Complete file-only orders when paid:** when every item in a paid order is a download-only product with a file, the order is marked completed right away. This is on by default.

## Where files are kept

Files are saved under the plugin's data folder with random names, outside the public web folder, and are only sent through the download link. The signing key is the `link-secret` file in the same data folder. Deleting it makes every link already handed out stop working, and a new key is made on the next start. Deleting a file in **Product files** removes it from the disk.
