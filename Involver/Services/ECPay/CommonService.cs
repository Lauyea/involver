using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace Involver.Services.ECPay
{
    public class CommonService
    {
        #region 加密
        public string GetSHA256(string value)
        {
            SHA256 sha256Hasher = SHA256.Create();
            byte[] data = sha256Hasher.ComputeHash(Encoding.Default.GetBytes(value));
            StringBuilder sBuilder = new StringBuilder();
            for (int i = 0; i < data.Length; i++)
            {
                sBuilder.Append(data[i].ToString("X2"));
            }

            return sBuilder.ToString();
        }
        #endregion
    }
}